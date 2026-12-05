using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using App.API.Controllers;
using App.Core.Ingestion;
using App.Core.Observability;

namespace App.API.Hosting;

public sealed class SelfMonitoringMiddleware(
    RequestDelegate next,
    SelfMonitorTelemetryBuffer buffer
)
{
    private static readonly string[] ExcludedPrefixes =
    [
        "/api/ingest",
        "/api/_lenser",
        "/api/hubs",
        "/api/openapi",
        "/api/scalar",
        "/version",
        "/favicon",
        "/icons",
        "/assets",
    ];

    private static readonly string[] ExcludedExtensions =
    [
        ".js",
        ".css",
        ".map",
        ".png",
        ".svg",
        ".ico",
        ".woff2",
        ".webmanifest",
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "/";
        if (ShouldExclude(path) || LenserSuppressionScope.IsSuppressed)
        {
            await next(context);
            return;
        }

        var startedAt = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();

        var traceParent = context.Request.Headers["traceparent"].FirstOrDefault();
        string traceId;
        string? parentSpanId = null;
        if (
            W3cTraceHelper.TryParseTraceParent(
                traceParent,
                out var parsedTrace,
                out var parsedParent
            )
        )
        {
            traceId = parsedTrace;
            parentSpanId = parsedParent;
        }
        else if (Activity.Current is { TraceId: var actTrace } && actTrace != default)
        {
            traceId = actTrace.ToHexString();
            if (Activity.Current.ParentSpanId != default)
            {
                parentSpanId = Activity.Current.ParentSpanId.ToHexString();
            }
        }
        else
        {
            traceId = W3cTraceHelper.NewTraceId();
        }

        var spanId = W3cTraceHelper.NewSpanId();

        string? requestBody = null;
        bool isBodyTruncated = false;
        var reqContentType = context.Request.ContentType;

        if (
            HttpMethods.IsPost(context.Request.Method)
            || HttpMethods.IsPut(context.Request.Method)
            || HttpMethods.IsPatch(context.Request.Method)
        )
        {
            if (
                !TelemetryRedactor.IsBinaryOrStreamingContentType(reqContentType)
                && (context.Request.ContentLength is null or <= TelemetryRedactor.MaxBodyChars * 2)
            )
            {
                try
                {
                    context.Request.EnableBuffering();
                    using var reader = new StreamReader(
                        context.Request.Body,
                        Encoding.UTF8,
                        detectEncodingFromByteOrderMarks: false,
                        bufferSize: 4096,
                        leaveOpen: true
                    );
                    var raw = await reader.ReadToEndAsync(context.RequestAborted);
                    context.Request.Body.Position = 0;
                    if (raw.Length > TelemetryRedactor.MaxBodyChars)
                    {
                        requestBody = raw[..TelemetryRedactor.MaxBodyChars];
                        isBodyTruncated = true;
                    }
                    else
                    {
                        requestBody = raw;
                    }
                }
                catch
                {
                    // Never fail host request during body buffering
                }
            }
        }

        var originalBodyStream = context.Response.Body;
        using var responseBuffer = new MemoryStream();
        var captureResponseBody = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
        if (captureResponseBody)
        {
            context.Response.Body = responseBuffer;
        }

        try
        {
            await next(context);
        }
        finally
        {
            sw.Stop();
            string? responseBody = null;

            if (captureResponseBody)
            {
                try
                {
                    if (responseBuffer.Length > 0)
                    {
                        if (
                            context.Response.StatusCode >= 400
                            && !TelemetryRedactor.IsBinaryOrStreamingContentType(
                                context.Response.ContentType
                            )
                        )
                        {
                            responseBuffer.Position = 0;
                            using var respReader = new StreamReader(
                                responseBuffer,
                                Encoding.UTF8,
                                detectEncodingFromByteOrderMarks: false,
                                bufferSize: 4096,
                                leaveOpen: true
                            );
                            var rawResp = await respReader.ReadToEndAsync();
                            if (rawResp.Length > TelemetryRedactor.MaxBodyChars)
                            {
                                responseBody = rawResp[..TelemetryRedactor.MaxBodyChars];
                                isBodyTruncated = true;
                            }
                            else
                            {
                                responseBody = rawResp;
                            }
                        }

                        responseBuffer.Position = 0;
                        await responseBuffer.CopyToAsync(originalBodyStream);
                    }
                }
                catch
                {
                    // Best-effort copy back
                }
                finally
                {
                    context.Response.Body = originalBodyStream;
                }
            }

            try
            {
                var reqHeaders = context.Request.Headers.ToDictionary(
                    h => h.Key,
                    h => string.Join(", ", h.Value.ToArray()),
                    StringComparer.OrdinalIgnoreCase
                );
                var respHeaders = context.Response.Headers.ToDictionary(
                    h => h.Key,
                    h => string.Join(", ", h.Value.ToArray()),
                    StringComparer.OrdinalIgnoreCase
                );

                var routeEndpoint = context.GetEndpoint() as RouteEndpoint;
                var routeTemplate = routeEndpoint?.RoutePattern.RawText;
                if (!string.IsNullOrWhiteSpace(routeTemplate) && !routeTemplate.StartsWith('/'))
                {
                    routeTemplate = "/" + routeTemplate;
                }

                var userId =
                    context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? context.User.FindFirst("sub")?.Value;

                buffer.EnqueueRequest(
                    new IngestInboundRequestItem(
                        TraceId: traceId,
                        SpanId: spanId,
                        ParentSpanId: parentSpanId,
                        Timestamp: startedAt,
                        Method: context.Request.Method,
                        RouteTemplate: routeTemplate,
                        Path: path,
                        QueryString: context.Request.QueryString.HasValue
                            ? context.Request.QueryString.Value
                            : null,
                        StatusCode: context.Response.StatusCode,
                        DurationMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                        ClientIp: IngestController.ResolveClientIp(context),
                        UserAgent: context.Request.Headers.UserAgent.FirstOrDefault(),
                        AuthenticatedUserId: userId,
                        RequestHeadersJson: TelemetryRedactor.RedactHeadersDictionary(reqHeaders),
                        ResponseHeadersJson: TelemetryRedactor.RedactHeadersDictionary(respHeaders),
                        RequestContentType: reqContentType,
                        RequestBody: requestBody,
                        ResponseContentType: context.Response.ContentType,
                        ResponseBody: responseBody,
                        RequestSizeBytes: context.Request.ContentLength,
                        ResponseSizeBytes: captureResponseBody
                            ? responseBuffer.Length
                            : context.Response.ContentLength,
                        IsBodyTruncated: isBodyTruncated
                    )
                );
            }
            catch
            {
                // Self-monitoring must never impact host responses
            }
        }
    }

    public static bool ShouldExclude(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var prefix in ExcludedPrefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var ext in ExcludedExtensions)
        {
            if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return path.EndsWith("ngsw.json", StringComparison.OrdinalIgnoreCase);
    }
}
