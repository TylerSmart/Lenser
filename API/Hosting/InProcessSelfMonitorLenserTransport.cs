using App.Core.Ingestion;
using App.Core.Observability;
using TylerSmart.Lenser.AspNetCore;
using TylerSmart.Lenser.Protocol;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class InProcessSelfMonitorLenserTransport(IServiceScopeFactory scopeFactory)
    : ILenserTransport
{
    public async Task SendBatchAsync(
        LenserBatchPayload batch,
        CancellationToken cancellationToken = default
    )
    {
        using var _1 = CoreSuppression.Begin();
        using var _2 = SdkSuppression.Begin();

        using var scope = scopeFactory.CreateScope();
        var ingestionService = scope.ServiceProvider.GetRequiredService<IIngestionService>();

        var mapped = new IngestBatchRequest(
            AppVersion: batch.AppVersion,
            Host: batch.Host is null
                ? null
                : new IngestHostDescriptor(
                    batch.Host.HostName,
                    batch.Host.InstanceId,
                    (HostRole)batch.Host.Role,
                    batch.Host.OsDescription,
                    batch.Host.Architecture,
                    batch.Host.CpuModel,
                    batch.Host.LogicalCores,
                    batch.Host.TotalMemoryMb,
                    batch.Host.GpuSummaryJson,
                    batch.Host.SdkVersion
                ),
            Requests: batch
                .Requests?.Select(r => new IngestInboundRequestItem(
                    r.TraceId,
                    r.SpanId,
                    r.ParentSpanId,
                    r.Timestamp,
                    r.Method,
                    r.RouteTemplate,
                    r.Path,
                    r.QueryString,
                    r.StatusCode,
                    r.DurationMs,
                    r.ClientIp,
                    r.UserAgent,
                    r.AuthenticatedUserId,
                    r.RequestHeadersJson,
                    r.ResponseHeadersJson,
                    r.RequestContentType,
                    r.RequestBody,
                    r.ResponseContentType,
                    r.ResponseBody,
                    r.RequestSizeBytes,
                    r.ResponseSizeBytes,
                    r.IsBodyTruncated,
                    (ThreatTagFlags)r.ThreatTags
                ))
                .ToList(),
            Spans: batch
                .Spans?.Select(s => new IngestDependencySpanItem(
                    s.TraceId,
                    s.SpanId,
                    s.ParentSpanId,
                    (DependencySpanKind)s.SpanKind,
                    s.Target,
                    s.OperationName,
                    s.DurationMs,
                    s.StatusCode,
                    s.Success,
                    s.MetadataJson,
                    s.Timestamp
                ))
                .ToList(),
            Logs: batch
                .Logs?.Select(l => new IngestLogEntryItem(
                    (TelemetrySourceRole)l.SourceRole,
                    (TelemetryLogLevel)l.Level,
                    l.Category,
                    l.Message,
                    l.MessageTemplate,
                    l.PropertiesJson,
                    l.TraceId,
                    l.SpanId,
                    l.Timestamp
                ))
                .ToList(),
            Exceptions: batch
                .Exceptions?.Select(e => new IngestExceptionItem(
                    e.ExceptionType,
                    e.Message,
                    e.StackTrace,
                    e.InnerExceptionsJson,
                    e.BreadcrumbsJson,
                    (TelemetrySourceRole)e.SourceRole,
                    e.TraceId,
                    e.SpanId,
                    e.InboundRequestSpanId,
                    e.RequestPath,
                    e.BrowserUrl,
                    e.ClientIp,
                    e.UserAgent,
                    e.AppVersion,
                    e.Timestamp
                ))
                .ToList(),
            WebVitals: batch
                .WebVitals?.Select(v => new IngestWebVitalsItem(
                    v.LcpMs,
                    v.InpMs,
                    v.ClsScore,
                    v.RoutePath,
                    v.Timestamp
                ))
                .ToList(),
            Metrics: batch
                .Metrics?.Select(m => new IngestMetricSampleItem(
                    m.Timestamp,
                    m.CpuPercent,
                    m.ProcessCpuPercent,
                    m.RamUsedMb,
                    m.RamTotalMb,
                    m.RamPercent,
                    m.ContainerMemoryLimitMb,
                    m.ContainerCpuLimitCores,
                    m.GcHeapMb,
                    m.Gen0Collections,
                    m.Gen1Collections,
                    m.Gen2Collections,
                    m.ThreadPoolQueueLength,
                    m.DiskUsedPercent,
                    m.GpuMetricsJson
                ))
                .ToList()
        );

        await ingestionService.IngestSelfMonitorBatchAsync(mapped, cancellationToken);
    }
}
