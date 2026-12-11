using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public sealed class LenserMiddleware(
    RequestDelegate next,
    LenserTelemetryQueue queue,
    IOptions<LenserOptions> options
)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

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
        var opts = options.Value;
        var path = context.Request.Path.Value ?? "/";

        if (
            opts.EnableBrowserRelay
            && HttpMethods.IsPost(context.Request.Method)
            && string.Equals(path, opts.BrowserRelayPath, StringComparison.OrdinalIgnoreCase)
        )
        {
            await HandleBrowserRelayAsync(context, opts);
            return;
        }

        if (ShouldExclude(path, opts.ExcludedPathPrefixes) || LenserSuppressionScope.IsSuppressed)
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
            LenserW3cTrace.TryParseTraceParent(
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
            traceId = LenserW3cTrace.NewTraceId();
        }

        // Bind a request Activity if none exists so EF Core / HttpClient / Serilog share this TraceId & SpanId
        Activity? createdActivity = null;
        if (Activity.Current is null)
        {
            createdActivity = new Activity("Lenser.HttpIn");
            createdActivity.SetParentId(
                ActivityTraceId.CreateFromString(traceId),
                parentSpanId is not null ? ActivitySpanId.CreateFromString(parentSpanId) : default,
                ActivityTraceFlags.Recorded
            );
            createdActivity.Start();
        }
        else if (parentSpanId is null && Activity.Current.ParentSpanId != default)
        {
            parentSpanId = Activity.Current.ParentSpanId.ToHexString();
        }

        var spanId =
            Activity.Current is { SpanId: var currentSpan } && currentSpan != default
                ? currentSpan.ToHexString()
                : LenserW3cTrace.NewSpanId();

        string? requestBody = null;
        var isBodyTruncated = false;
        var reqContentType = context.Request.ContentType;

        if (
            opts.CaptureRequestBodies
            && (
                HttpMethods.IsPost(context.Request.Method)
                || HttpMethods.IsPut(context.Request.Method)
                || HttpMethods.IsPatch(context.Request.Method)
            )
            && !LenserRedactor.IsBinaryOrStreamingContentType(reqContentType)
            && (context.Request.ContentLength is null or <= LenserRedactor.MaxBodyChars * 2)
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
                if (raw.Length > opts.MaxBodyChars)
                {
                    requestBody = raw[..opts.MaxBodyChars];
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

        var originalBodyStream = context.Response.Body;
        using var responseBuffer = new MemoryStream();
        var captureResponseBody = opts.CaptureErrorResponseBodies;
        if (captureResponseBody)
        {
            context.Response.Body = responseBuffer;
        }

        Exception? capturedException = null;
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            capturedException = ex;
            throw;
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
                            && !LenserRedactor.IsBinaryOrStreamingContentType(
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
                            if (rawResp.Length > opts.MaxBodyChars)
                            {
                                responseBody = rawResp[..opts.MaxBodyChars];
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
                var clientIp = ResolveClientIp(context);
                var userAgent = context.Request.Headers.UserAgent.FirstOrDefault();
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

                var effectiveStatus =
                    capturedException is not null && context.Response.StatusCode < 400
                        ? 500
                        : context.Response.StatusCode;

                queue.EnqueueRequest(
                    new LenserRequestPayload(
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
                        StatusCode: effectiveStatus,
                        DurationMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                        ClientIp: clientIp,
                        UserAgent: userAgent,
                        AuthenticatedUserId: userId,
                        RequestHeadersJson: LenserRedactor.RedactHeadersDictionary(reqHeaders),
                        ResponseHeadersJson: LenserRedactor.RedactHeadersDictionary(respHeaders),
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

                var handlerError = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                var exToRecord = capturedException ?? handlerError;
                if (exToRecord is not null)
                {
                    queue.EnqueueException(
                        new LenserExceptionPayload(
                            ExceptionType: exToRecord.GetType().FullName
                                ?? exToRecord.GetType().Name,
                            Message: exToRecord.Message,
                            StackTrace: exToRecord.StackTrace,
                            InnerExceptionsJson: BuildInnerExceptionsJson(exToRecord),
                            SourceRole: LenserSourceRole.DotNetApi,
                            TraceId: traceId,
                            SpanId: spanId,
                            InboundRequestSpanId: spanId,
                            RequestPath: path,
                            ClientIp: clientIp,
                            UserAgent: userAgent,
                            AppVersion: opts.AppVersion,
                            Timestamp: DateTimeOffset.UtcNow
                        )
                    );
                }
            }
            catch
            {
                // Never fail host execution
            }
            finally
            {
                createdActivity?.Stop();
                createdActivity?.Dispose();
            }
        }
    }

    private async Task HandleBrowserRelayAsync(HttpContext context, LenserOptions opts)
    {
        using var _ = LenserSuppressionScope.Begin();
        try
        {
            var payload = await JsonSerializer.DeserializeAsync<LenserBatchPayload>(
                context.Request.Body,
                JsonOptions,
                context.RequestAborted
            );
            if (payload is not null)
            {
                var clientIp = ResolveClientIp(context);
                var userAgent = context.Request.Headers.UserAgent.FirstOrDefault();

                if (payload.Spans is { Count: > 0 })
                {
                    foreach (var span in payload.Spans)
                    {
                        queue.EnqueueSpan(span);
                    }
                }

                if (payload.Logs is { Count: > 0 })
                {
                    foreach (var log in payload.Logs)
                    {
                        queue.EnqueueLog(log);
                    }
                }

                if (payload.Exceptions is { Count: > 0 })
                {
                    foreach (var ex in payload.Exceptions)
                    {
                        queue.EnqueueException(
                            ex with
                            {
                                SourceRole = LenserSourceRole.AngularClient,
                                ClientIp = ex.ClientIp ?? clientIp,
                                UserAgent = ex.UserAgent ?? userAgent,
                                AppVersion = ex.AppVersion ?? payload.AppVersion ?? opts.AppVersion,
                            }
                        );
                    }
                }

                if (payload.WebVitals is { Count: > 0 })
                {
                    foreach (var vital in payload.WebVitals)
                    {
                        queue.EnqueueWebVitals(vital);
                    }
                }
            }

            context.Response.StatusCode = StatusCodes.Status202Accepted;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"accepted\":true}", context.RequestAborted);
        }
        catch
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status202Accepted;
            }
        }
    }

    public static bool IsExcludedPrefix(string path, IReadOnlyList<string> excludedPrefixes)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        foreach (var prefix in excludedPrefixes)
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

    public static bool ShouldExclude(string path, IReadOnlyList<string> excludedPrefixes)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsExcludedPrefix(path, excludedPrefixes);
    }

    private static string? ResolveClientIp(HttpContext context)
    {
        var cfIp = context.Request.Headers["CF-Connecting-IP"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(cfIp))
        {
            return cfIp.Trim();
        }

        var xff = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(xff))
        {
            var first = xff.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(first))
            {
                return first;
            }
        }

        return context.Connection.RemoteIpAddress?.ToString();
    }

    private static string? BuildInnerExceptionsJson(Exception ex)
    {
        if (ex.InnerException is null)
        {
            return null;
        }

        var inners = new List<object>();
        var current = ex.InnerException;
        var depth = 0;
        while (current is not null && depth < 5)
        {
            inners.Add(
                new
                {
                    type = current.GetType().FullName ?? current.GetType().Name,
                    message = current.Message,
                    stackTrace = current.StackTrace,
                }
            );
            current = current.InnerException;
            depth++;
        }

        return JsonSerializer.Serialize(inners, JsonOptions);
    }
}

public sealed class LenserStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<LenserMiddleware>();
            next(app);
        };
    }
}
