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

        if (LenserSuppressionScope.IsSuppressed)
        {
            await next(context);
            return;
        }

        if (
            ShouldExclude(
                path,
                context.Request.QueryString.Value,
                context.Request.Headers.UserAgent.FirstOrDefault(),
                opts
            )
        )
        {
            using var _ = LenserSuppressionScope.Begin();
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
        var captureResponseBody = opts.CaptureErrorResponseBodies;
        using var errorTeeStream = captureResponseBody
            ? new LenserErrorTeeStream(
                originalBodyStream,
                () => context.Response.StatusCode,
                () => context.Response.ContentType,
                opts.MaxBodyChars
            )
            : null;
        if (errorTeeStream is not null)
        {
            context.Response.Body = errorTeeStream;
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

            if (errorTeeStream is not null)
            {
                context.Response.Body = originalBodyStream;
                if (context.Response.StatusCode >= 400)
                {
                    (responseBody, var respTruncated) = errorTeeStream.ReadCapturedErrorBody(
                        opts.MaxBodyChars
                    );
                    if (respTruncated)
                    {
                        isBodyTruncated = true;
                    }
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
                        ResponseSizeBytes: errorTeeStream is not null
                            ? errorTeeStream.TotalBytesWritten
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
        const int maxRelayBytes = 512 * 1024;
        try
        {
            if (context.Request.ContentLength is > maxRelayBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            var origin = context.Request.Headers.Origin.ToString();
            if (!string.IsNullOrWhiteSpace(origin))
            {
                var normalizedOrigin = origin.Trim().TrimEnd('/');
                if (!Uri.TryCreate(normalizedOrigin, UriKind.Absolute, out var originUri))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }

                var isSameAuthority = string.Equals(
                    originUri.Authority,
                    context.Request.Host.Value,
                    StringComparison.OrdinalIgnoreCase
                );
                var isAllowedConfigured = opts.AllowedBrowserRelayOrigins.Any(o =>
                    string.Equals(
                        o.Trim().TrimEnd('/'),
                        normalizedOrigin,
                        StringComparison.OrdinalIgnoreCase
                    )
                );

                if (!isSameAuthority && !isAllowedConfigured)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }

            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            var totalBytes = 0;
            while (true)
            {
                var read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted);
                if (read == 0)
                {
                    break;
                }

                totalBytes += read;
                if (totalBytes > maxRelayBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted);
            }

            if (buffer.Length == 0)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            buffer.Position = 0;
            var payload = await JsonSerializer.DeserializeAsync<LenserBatchPayload>(
                buffer,
                JsonOptions,
                context.RequestAborted
            );
            if (payload is not null)
            {
                var totalItems =
                    (payload.Requests?.Count ?? 0)
                    + (payload.Spans?.Count ?? 0)
                    + (payload.Logs?.Count ?? 0)
                    + (payload.Exceptions?.Count ?? 0)
                    + (payload.Metrics?.Count ?? 0)
                    + (payload.WebVitals?.Count ?? 0);
                if (totalItems > 250)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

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
        catch (JsonException)
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
            }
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

    public static bool ShouldExclude(
        string path,
        string? queryString,
        string? userAgent,
        LenserOptions opts
    )
    {
        if (string.IsNullOrWhiteSpace(path) || IsExcludedPrefix(path, opts.ExcludedPathPrefixes))
        {
            return true;
        }

        if (opts.IncludedPathPrefixes.Count == 0)
        {
            return false;
        }

        foreach (var prefix in opts.IncludedPathPrefixes)
        {
            if (
                !string.IsNullOrWhiteSpace(prefix)
                && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            )
            {
                return false;
            }
        }

        if (opts.CaptureThreatProbesOutsideIncludedPaths)
        {
            var tags = LenserThreatTagger.Classify(path, queryString, 200, userAgent);
            if ((tags & ~LenserThreatTags.AuthFailure) != LenserThreatTags.None)
            {
                return false;
            }
        }

        return true;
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

    private sealed class LenserErrorTeeStream(
        Stream inner,
        Func<int> getStatusCode,
        Func<string?> getContentType,
        int maxBodyChars
    ) : Stream
    {
        private readonly int _maxBufferBytes = Math.Max(1024, maxBodyChars * 4);
        private MemoryStream? _capturedErrorBytes;
        private bool _captureTruncated;

        public long TotalBytesWritten { get; private set; }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            TotalBytesWritten += count;
            TeeIfError(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            TotalBytesWritten += buffer.Length;
            TeeIfError(buffer);
        }

        public override async Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        )
        {
            await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
            TotalBytesWritten += count;
            TeeIfError(buffer.AsSpan(offset, count));
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            await inner.WriteAsync(buffer, cancellationToken);
            TotalBytesWritten += buffer.Length;
            TeeIfError(buffer.Span);
        }

        public (string? Body, bool Truncated) ReadCapturedErrorBody(int maxChars)
        {
            if (_capturedErrorBytes is null || _capturedErrorBytes.Length == 0)
            {
                return (null, false);
            }

            var raw = Encoding.UTF8.GetString(
                _capturedErrorBytes.GetBuffer(),
                0,
                (int)_capturedErrorBytes.Length
            );
            if (raw.Length > maxChars)
            {
                return (raw[..maxChars], true);
            }

            return (raw, _captureTruncated);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _capturedErrorBytes?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void TeeIfError(ReadOnlySpan<byte> data)
        {
            if (data.Length == 0 || getStatusCode() < 400)
            {
                return;
            }

            if (LenserRedactor.IsBinaryOrStreamingContentType(getContentType()))
            {
                return;
            }

            _capturedErrorBytes ??= new MemoryStream();
            var remaining = _maxBufferBytes - (int)_capturedErrorBytes.Length;
            if (remaining <= 0)
            {
                _captureTruncated = true;
                return;
            }

            var toCopy = Math.Min(remaining, data.Length);
            _capturedErrorBytes.Write(data[..toCopy]);
            if (toCopy < data.Length)
            {
                _captureTruncated = true;
            }
        }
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
