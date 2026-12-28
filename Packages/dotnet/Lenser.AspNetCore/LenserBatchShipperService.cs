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
    private readonly LenserHardwareSampler _sampler = new();
    private readonly SemaphoreSlim _flushLock = new(1, 1);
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
        await _flushLock.WaitAsync(cancellationToken);
        try
        {
            var opts = options.Value;
            var now = DateTimeOffset.UtcNow;

            if (
                opts.EnableHardwareMetrics
                && (
                    !_lastMetricSampleAt.HasValue
                    || now - _lastMetricSampleAt.Value
                        >= TimeSpan.FromSeconds(
                            Math.Clamp(opts.MetricsSampleIntervalSeconds, 5, 3600)
                        )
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

            var (resolvedHostName, resolvedInstanceId) = ResolveHostIdentity(opts);

            var host = new LenserHostPayload(
                HostName: resolvedHostName,
                InstanceId: resolvedInstanceId,
                Role: LenserHostRole.DotNetApi,
                OsDescription: RuntimeInformation.OSDescription,
                Architecture: RuntimeInformation.OSArchitecture.ToString(),
                CpuModel: _cachedCpuModel,
                LogicalCores: Environment.ProcessorCount,
                TotalMemoryMb: _cachedTotalMemoryMb,
                GpuSummaryJson: _cachedGpuSummaryJson,
                SdkVersion: opts.AppVersion
                    ?? typeof(LenserBatchShipperService).Assembly.GetName().Version?.ToString(3)
                    ?? "1.0.0"
            );

            var batch = queue.DrainBatch(Math.Max(1, opts.BatchSize), opts.AppVersion, host);
            if (batch is null)
            {
                return;
            }

            using var _ = LenserSuppressionScope.Begin();
            await transport.SendBatchAsync(batch, cancellationToken);
        }
        finally
        {
            _flushLock.Release();
        }
    }

    public static (string HostName, string InstanceId) ResolveHostIdentity(
        LenserOptions opts,
        Func<string, string?>? getEnv = null,
        string? machineName = null,
        bool? isContainer = null
    )
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var rawMachine = string.IsNullOrWhiteSpace(machineName)
            ? Environment.MachineName
            : machineName.Trim();
        var runningInContainer =
            isContainer
            ?? (
                string.Equals(
                    getEnv("DOTNET_RUNNING_IN_CONTAINER"),
                    "true",
                    StringComparison.OrdinalIgnoreCase
                ) || File.Exists("/.dockerenv")
            );

        var configuredHost = !string.IsNullOrWhiteSpace(opts.HostName)
            ? opts.HostName
            : getEnv("LENSER_HOST_NAME");

        string hostName;
        if (!string.IsNullOrWhiteSpace(configuredHost))
        {
            hostName = configuredHost.Trim();
        }
        else if (runningInContainer && IsEphemeralContainerId(rawMachine))
        {
            hostName = "docker-container";
        }
        else
        {
            hostName = rawMachine;
        }

        var configuredInstance = !string.IsNullOrWhiteSpace(opts.InstanceId)
            ? opts.InstanceId
            : getEnv("LENSER_INSTANCE_ID");

        var instanceId = !string.IsNullOrWhiteSpace(configuredInstance)
            ? configuredInstance.Trim()
            : "dotnet-api";

        return (hostName, instanceId);
    }

    public static bool IsEphemeralContainerId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 12)
        {
            return false;
        }

        foreach (var ch in value)
        {
            var isHex = (ch is >= '0' and <= '9') || (ch is >= 'a' and <= 'f');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    public override void Dispose()
    {
        _flushLock.Dispose();
        base.Dispose();
    }
}
