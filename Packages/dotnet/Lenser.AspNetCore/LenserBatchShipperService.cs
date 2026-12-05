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
        if (!queue.HasPending)
        {
            return;
        }

        var opts = options.Value;
        var host = new LenserHostPayload(
            HostName: Environment.MachineName,
            InstanceId: InstanceId,
            Role: LenserHostRole.DotNetApi,
            OsDescription: RuntimeInformation.OSDescription,
            Architecture: RuntimeInformation.OSArchitecture.ToString(),
            LogicalCores: Environment.ProcessorCount,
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
