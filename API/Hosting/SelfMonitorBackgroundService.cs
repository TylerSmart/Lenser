using System.Runtime.InteropServices;
using App.API.Http;
using App.Core.Ingestion;
using App.Core.Observability;

namespace App.API.Hosting;

public sealed class SelfMonitorBackgroundService(
    IServiceScopeFactory scopeFactory,
    SelfMonitorTelemetryBuffer buffer
) : BackgroundService
{
    private static readonly string InstanceId = Guid.NewGuid().ToString("N")[..12];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                await FlushNowAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Keep background shipper resilient
            }
        }
    }

    public async Task FlushNowAsync(CancellationToken cancellationToken = default)
    {
        if (!buffer.HasPending)
        {
            return;
        }

        using var _ = LenserSuppressionScope.Begin();
        var (requests, logs) = buffer.DrainBatch(100);
        if (requests.Count == 0 && logs.Count == 0)
        {
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var ingestionService = scope.ServiceProvider.GetRequiredService<IIngestionService>();

        var host = new IngestHostDescriptor(
            HostName: Environment.MachineName,
            InstanceId: InstanceId,
            Role: HostRole.DotNetApi,
            OsDescription: RuntimeInformation.OSDescription,
            Architecture: RuntimeInformation.OSArchitecture.ToString(),
            LogicalCores: Environment.ProcessorCount,
            SdkVersion: ApiBuildVersion.Info.Version
        );

        await ingestionService.IngestSelfMonitorBatchAsync(
            new IngestBatchRequest(
                AppVersion: ApiBuildVersion.Info.Version,
                Host: host,
                Requests: requests,
                Logs: logs
            ),
            cancellationToken
        );
    }
}
