using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public sealed class LenserBatchShipperService(
    LenserTelemetryQueue queue,
    ILenserTransport transport,
    IOptions<LenserOptions> options
) : BackgroundService
{
    private static readonly string InstanceId = Guid.NewGuid().ToString("N")[..12];

    private readonly LenserHardwareSampler _sampler = new();
    private DateTimeOffset? _lastMetricSampleAt;
    private string? _cachedCpuModel;
    private long? _cachedTotalMemoryMb;
    private string? _cachedGpuSummaryJson;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delayMs = Math.Clamp(options.Value.FlushIntervalMs, 100, 60_000);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), stoppingToken);
                await FlushNowAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Keep shipper resilient
            }
        }
    }

    public async Task FlushNowAsync(CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var now = DateTimeOffset.UtcNow;

        if (
            opts.EnableHardwareMetrics
            && (
                !_lastMetricSampleAt.HasValue
                || now - _lastMetricSampleAt.Value
                    >= TimeSpan.FromSeconds(Math.Clamp(opts.MetricsSampleIntervalSeconds, 5, 3600))
            )
        )
        {
            _lastMetricSampleAt = now;
            var hw = await _sampler.SampleAsync(includeDotNetRuntime: true, cancellationToken);
            _cachedCpuModel ??= hw.CpuModel;
            _cachedTotalMemoryMb ??= hw.TotalMemoryMb;
            _cachedGpuSummaryJson = hw.GpuSummaryJson ?? _cachedGpuSummaryJson;
            queue.EnqueueMetric(hw.Sample);
        }

        if (!queue.HasPending)
        {
            return;
        }

        var host = new LenserHostPayload(
            HostName: Environment.MachineName,
            InstanceId: InstanceId,
            Role: LenserHostRole.DotNetApi,
            OsDescription: RuntimeInformation.OSDescription,
            Architecture: RuntimeInformation.OSArchitecture.ToString(),
            CpuModel: _cachedCpuModel,
            LogicalCores: Environment.ProcessorCount,
            TotalMemoryMb: _cachedTotalMemoryMb,
            GpuSummaryJson: _cachedGpuSummaryJson,
            SdkVersion: opts.AppVersion ?? "0.1.0"
        );

        var batch = queue.DrainBatch(Math.Max(1, opts.BatchSize), opts.AppVersion, host);
        if (batch is null)
        {
            return;
        }

        using var _ = LenserSuppressionScope.Begin();
        await transport.SendBatchAsync(batch, cancellationToken);
    }
}
