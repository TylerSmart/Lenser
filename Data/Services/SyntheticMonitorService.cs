using System.Diagnostics;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Observability;
using App.Core.Synthetics;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;

namespace App.Data.Services;

public sealed class SyntheticMonitorService(AppDbContext dbContext) : ISyntheticMonitorService
{
    private static readonly HttpRequestOptionsKey<bool> LenserInternalMarker = new(
        "Lenser.SdkInternalRequest"
    );
    private static readonly HttpClient SharedPlainHttpClient = new(
        new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 }
    );

    public async Task<IReadOnlyList<SyntheticMonitorSummaryDto>> GetMonitorsAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.SyntheticMonitors.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);
        if (filterIds is { Count: > 0 })
        {
            query = query.Where(m =>
                m.ApplicationId.HasValue && filterIds.Contains(m.ApplicationId.Value)
            );
        }

        var monitors = await query
            .Include(m => m.Application)
            .OrderBy(m => m.Name)
            .ToListAsync(cancellationToken);

        if (monitors.Count == 0)
        {
            return [];
        }

        var monitorIds = monitors.Select(m => m.Id).ToList();
        var since24h = DateTimeOffset.UtcNow.AddHours(-24);
        var checks24h = await dbContext
            .SyntheticCheckResults.AsNoTracking()
            .Where(r => monitorIds.Contains(r.SyntheticMonitorId) && r.Timestamp >= since24h)
            .OrderByDescending(r => r.Timestamp)
            .ToListAsync(cancellationToken);

        var checksByMonitor = checks24h
            .GroupBy(c => c.SyntheticMonitorId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return monitors
            .Select(m => ToSummaryDto(m, checksByMonitor.GetValueOrDefault(m.Id) ?? []))
            .ToList();
    }

    public async Task<SyntheticMonitorDetailDto?> GetMonitorDetailAsync(
        Guid id,
        int historyHours = 24,
        CancellationToken cancellationToken = default
    )
    {
        var monitor = await dbContext
            .SyntheticMonitors.AsNoTracking()
            .Include(m => m.Application)
            .FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

        if (monitor is null)
        {
            return null;
        }

        var clampedHours = Math.Clamp(historyHours, 1, 24 * 30);
        var since = DateTimeOffset.UtcNow.AddHours(-clampedHours);
        var history = await dbContext
            .SyntheticCheckResults.AsNoTracking()
            .Where(r => r.SyntheticMonitorId == id && r.Timestamp >= since)
            .OrderByDescending(r => r.Timestamp)
            .Take(500)
            .ToListAsync(cancellationToken);

        var recent24hCutoff = DateTimeOffset.UtcNow.AddHours(-24);
        var recent24h = history.Where(h => h.Timestamp >= recent24hCutoff).ToList();
        var summary = ToSummaryDto(monitor, recent24h);
        var mappedHistory = history.OrderBy(h => h.Timestamp).Select(ToPointDto).ToList();

        return new SyntheticMonitorDetailDto(summary, mappedHistory);
    }

    public async Task<SyntheticMonitorSummaryDto> CreateMonitorAsync(
        CreateSyntheticMonitorRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var name = request.Name.Trim();
        var target = request.TargetUrlOrHost.Trim();
        ValidateMonitorFields(name, request.MonitorType, target);

        if (request.ApplicationId.HasValue)
        {
            var appExists = await dbContext
                .Applications.AsNoTracking()
                .AnyAsync(a => a.Id == request.ApplicationId.Value, cancellationToken);
            if (!appExists)
            {
                throw new NotFoundException(
                    $"Application '{request.ApplicationId.Value}' was not found."
                );
            }
        }

        var entity = new SyntheticMonitor
        {
            Id = Guid.NewGuid(),
            ApplicationId = request.ApplicationId,
            Name = name,
            MonitorType = request.MonitorType,
            TargetUrlOrHost = target,
            ExpectedStatusCode = request.ExpectedStatusCode,
            ExpectedBodySubstring = string.IsNullOrWhiteSpace(request.ExpectedBodySubstring)
                ? null
                : request.ExpectedBodySubstring.Trim(),
            IntervalSeconds = request.IntervalSeconds,
            TimeoutSeconds = request.TimeoutSeconds,
            SslWarningDays = request.SslWarningDays,
            IsEnabled = request.IsEnabled,
        };

        dbContext.SyntheticMonitors.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetMonitorDetailAsync(entity.Id, 24, cancellationToken))!.Monitor;
    }

    public async Task<SyntheticMonitorSummaryDto> UpdateMonitorAsync(
        Guid id,
        UpdateSyntheticMonitorRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.SyntheticMonitors.FirstOrDefaultAsync(
                m => m.Id == id,
                cancellationToken
            ) ?? throw new NotFoundException($"Synthetic monitor '{id}' was not found.");

        var name = request.Name.Trim();
        var target = request.TargetUrlOrHost.Trim();
        ValidateMonitorFields(name, request.MonitorType, target);

        if (request.ApplicationId.HasValue)
        {
            var appExists = await dbContext
                .Applications.AsNoTracking()
                .AnyAsync(a => a.Id == request.ApplicationId.Value, cancellationToken);
            if (!appExists)
            {
                throw new NotFoundException(
                    $"Application '{request.ApplicationId.Value}' was not found."
                );
            }
        }

        entity.ApplicationId = request.ApplicationId;
        entity.Name = name;
        entity.MonitorType = request.MonitorType;
        entity.TargetUrlOrHost = target;
        entity.ExpectedStatusCode = request.ExpectedStatusCode;
        entity.ExpectedBodySubstring = string.IsNullOrWhiteSpace(request.ExpectedBodySubstring)
            ? null
            : request.ExpectedBodySubstring.Trim();
        entity.IntervalSeconds = request.IntervalSeconds;
        entity.TimeoutSeconds = request.TimeoutSeconds;
        entity.SslWarningDays = request.SslWarningDays;
        entity.IsEnabled = request.IsEnabled;

        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetMonitorDetailAsync(entity.Id, 24, cancellationToken))!.Monitor;
    }

    public async Task<bool> DeleteMonitorAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.SyntheticMonitors.FirstOrDefaultAsync(
            m => m.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        dbContext.SyntheticMonitors.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<SyntheticCheckPointDto> RunCheckAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var monitor =
            await dbContext.SyntheticMonitors.FirstOrDefaultAsync(
                m => m.Id == id,
                cancellationToken
            ) ?? throw new NotFoundException($"Synthetic monitor '{id}' was not found.");

        var result = await ExecuteCheckInternalAsync(monitor, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToPointDto(result);
    }

    public async Task<int> RunDueChecksAsync(CancellationToken cancellationToken = default)
    {
        using var _ = CoreSuppression.Begin();

        var now = DateTimeOffset.UtcNow;
        var enabledMonitors = await dbContext
            .SyntheticMonitors.Where(m => m.IsEnabled)
            .ToListAsync(cancellationToken);

        var dueMonitors = enabledMonitors
            .Where(m =>
                !m.LastCheckedAt.HasValue
                || m.LastCheckedAt.Value <= now.AddSeconds(-Math.Max(15, m.IntervalSeconds))
            )
            .ToList();

        if (dueMonitors.Count == 0)
        {
            return 0;
        }

        foreach (var monitor in dueMonitors)
        {
            await ExecuteCheckInternalAsync(monitor, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return dueMonitors.Count;
    }

    private async Task<SyntheticCheckResult> ExecuteCheckInternalAsync(
        SyntheticMonitor monitor,
        CancellationToken cancellationToken
    )
    {
        using var _ = CoreSuppression.Begin();

        var now = DateTimeOffset.UtcNow;
        SyntheticCheckStatus status;
        int? statusCode = null;
        double latencyMs = 0;
        string? errorMessage = null;
        DateTimeOffset? sslExpiresAt = null;
        int? sslDaysRemaining = null;

        if (monitor.TargetUrlOrHost.StartsWith("mock://", StringComparison.OrdinalIgnoreCase))
        {
            (status, statusCode, latencyMs, errorMessage, sslExpiresAt, sslDaysRemaining) =
                SimulateMockTarget(monitor, now);
        }
        else if (monitor.MonitorType == SyntheticMonitorType.Tcp)
        {
            (status, latencyMs, errorMessage) = await ExecuteTcpCheckAsync(
                monitor,
                cancellationToken
            );
        }
        else
        {
            (status, statusCode, latencyMs, errorMessage, sslExpiresAt, sslDaysRemaining) =
                await ExecuteHttpCheckAsync(monitor, now, cancellationToken);
        }

        var checkEntity = new SyntheticCheckResult
        {
            Id = Guid.NewGuid(),
            SyntheticMonitorId = monitor.Id,
            Timestamp = now,
            Status = status,
            StatusCode = statusCode,
            LatencyMs = Math.Round(Math.Max(0, latencyMs), 2),
            ErrorMessage = Truncate(errorMessage, 1000),
            SslExpiresAt = sslExpiresAt,
            SslDaysRemaining = sslDaysRemaining,
        };
        dbContext.SyntheticCheckResults.Add(checkEntity);

        monitor.LastStatus = status;
        monitor.LastCheckedAt = now;
        monitor.LastLatencyMs = checkEntity.LatencyMs;
        monitor.LastStatusCode = statusCode;
        monitor.LastError = checkEntity.ErrorMessage;
        monitor.SslExpiresAt = sslExpiresAt;
        monitor.ConsecutiveFailures =
            status == SyntheticCheckStatus.Down ? monitor.ConsecutiveFailures + 1 : 0;

        return checkEntity;
    }

    private static (
        SyntheticCheckStatus Status,
        int? StatusCode,
        double LatencyMs,
        string? ErrorMessage,
        DateTimeOffset? SslExpiresAt,
        int? SslDaysRemaining
    ) SimulateMockTarget(SyntheticMonitor monitor, DateTimeOffset now)
    {
        var raw = monitor.TargetUrlOrHost.Trim().ToLowerInvariant();
        if (raw.Contains("down", StringComparison.Ordinal))
        {
            return (
                SyntheticCheckStatus.Down,
                monitor.MonitorType == SyntheticMonitorType.Http ? 503 : null,
                12.4,
                "Simulated downstream outage (mock://down).",
                null,
                null
            );
        }

        if (raw.Contains("ssl-expiring", StringComparison.Ordinal))
        {
            var expires = now.AddDays(5);
            return (
                SyntheticCheckStatus.Degraded,
                monitor.ExpectedStatusCode,
                31.2,
                "TLS certificate expires in 5 days.",
                expires,
                5
            );
        }

        if (raw.Contains("slow", StringComparison.Ordinal))
        {
            return (
                SyntheticCheckStatus.Degraded,
                monitor.ExpectedStatusCode,
                1850.0,
                "Response exceeded 1,500 ms latency threshold.",
                now.AddDays(90),
                90
            );
        }

        return (
            SyntheticCheckStatus.Up,
            monitor.MonitorType == SyntheticMonitorType.Http ? monitor.ExpectedStatusCode : null,
            24.5,
            null,
            monitor.MonitorType == SyntheticMonitorType.Http ? now.AddDays(90) : null,
            monitor.MonitorType == SyntheticMonitorType.Http ? 90 : null
        );
    }

    private async Task<(
        SyntheticCheckStatus Status,
        int? StatusCode,
        double LatencyMs,
        string? ErrorMessage,
        DateTimeOffset? SslExpiresAt,
        int? SslDaysRemaining
    )> ExecuteHttpCheckAsync(
        SyntheticMonitor monitor,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (!Uri.TryCreate(monitor.TargetUrlOrHost, UriKind.Absolute, out var uri))
        {
            return (SyntheticCheckStatus.Down, null, 0, "Invalid target URL.", null, null);
        }

        DateTimeOffset? capturedCertExpiry = null;
        var isHttps = uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(monitor.TimeoutSeconds, 1, 120)));

        SocketsHttpHandler? customHandler = null;
        HttpClient? disposableClient = null;
        HttpClient client;
        if (isHttps)
        {
            customHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
            };
            customHandler.SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, sslPolicyErrors) =>
                {
                    if (certificate is not null)
                    {
                        using var x509 = new X509Certificate2(certificate);
                        capturedCertExpiry = new DateTimeOffset(
                            DateTime.SpecifyKind(x509.NotAfter.ToUniversalTime(), DateTimeKind.Utc)
                        );
                    }

                    return sslPolicyErrors == SslPolicyErrors.None;
                },
            };
            disposableClient = new HttpClient(customHandler);
            client = disposableClient;
        }
        else
        {
            client = SharedPlainHttpClient;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Options.Set(LenserInternalMarker, true);
            using var resp = await client.SendAsync(
                req,
                HttpCompletionOption.ResponseContentRead,
                timeoutCts.Token
            );
            sw.Stop();

            var code = (int)resp.StatusCode;
            int? daysRemaining = capturedCertExpiry.HasValue
                ? (int)
                    Math.Round(
                        (capturedCertExpiry.Value - now).TotalDays,
                        MidpointRounding.AwayFromZero
                    )
                : null;

            if (code != monitor.ExpectedStatusCode)
            {
                return (
                    SyntheticCheckStatus.Down,
                    code,
                    sw.Elapsed.TotalMilliseconds,
                    $"Expected HTTP {monitor.ExpectedStatusCode}, got {code}.",
                    capturedCertExpiry,
                    daysRemaining
                );
            }

            if (!string.IsNullOrWhiteSpace(monitor.ExpectedBodySubstring))
            {
                var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
                if (
                    !body.Contains(
                        monitor.ExpectedBodySubstring,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return (
                        SyntheticCheckStatus.Down,
                        code,
                        sw.Elapsed.TotalMilliseconds,
                        $"Response body did not contain '{monitor.ExpectedBodySubstring}'.",
                        capturedCertExpiry,
                        daysRemaining
                    );
                }
            }

            if (
                daysRemaining.HasValue
                && monitor.SslWarningDays.HasValue
                && daysRemaining.Value <= monitor.SslWarningDays.Value
            )
            {
                return (
                    SyntheticCheckStatus.Degraded,
                    code,
                    sw.Elapsed.TotalMilliseconds,
                    $"TLS certificate expires in {daysRemaining.Value} day(s).",
                    capturedCertExpiry,
                    daysRemaining
                );
            }

            return (
                SyntheticCheckStatus.Up,
                code,
                sw.Elapsed.TotalMilliseconds,
                null,
                capturedCertExpiry,
                daysRemaining
            );
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return (
                SyntheticCheckStatus.Down,
                null,
                sw.Elapsed.TotalMilliseconds,
                $"Timed out after {monitor.TimeoutSeconds}s.",
                capturedCertExpiry,
                null
            );
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (
                SyntheticCheckStatus.Down,
                null,
                sw.Elapsed.TotalMilliseconds,
                ex.Message,
                capturedCertExpiry,
                null
            );
        }
        finally
        {
            disposableClient?.Dispose();
            customHandler?.Dispose();
        }
    }

    private static async Task<(
        SyntheticCheckStatus Status,
        double LatencyMs,
        string? ErrorMessage
    )> ExecuteTcpCheckAsync(SyntheticMonitor monitor, CancellationToken cancellationToken)
    {
        if (!TryParseHostPort(monitor.TargetUrlOrHost, out var host, out var port))
        {
            return (
                SyntheticCheckStatus.Down,
                0,
                "TCP target must use host:port format (e.g. db.lan:5432)."
            );
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(monitor.TimeoutSeconds, 1, 120)));

        var sw = Stopwatch.StartNew();
        try
        {
            using var tcpClient = new TcpClient();
            await tcpClient.ConnectAsync(host, port, timeoutCts.Token);
            sw.Stop();
            return (SyntheticCheckStatus.Up, sw.Elapsed.TotalMilliseconds, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return (
                SyntheticCheckStatus.Down,
                sw.Elapsed.TotalMilliseconds,
                $"TCP connect to {host}:{port} timed out after {monitor.TimeoutSeconds}s."
            );
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (SyntheticCheckStatus.Down, sw.Elapsed.TotalMilliseconds, ex.Message);
        }
    }

    private static void ValidateMonitorFields(
        string name,
        SyntheticMonitorType monitorType,
        string target
    )
    {
        if (name.Length < 2)
        {
            throw new DomainValidationException(
                "Monitor name must be at least 2 characters.",
                "Invalid synthetic monitor"
            );
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            throw new DomainValidationException(
                "Target URL or host:port is required.",
                "Invalid synthetic monitor"
            );
        }

        if (target.StartsWith("mock://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (monitorType == SyntheticMonitorType.Http)
        {
            if (
                !Uri.TryCreate(target, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            )
            {
                throw new DomainValidationException(
                    "HTTP monitors require an http://, https://, or mock:// URL.",
                    "Invalid synthetic monitor target"
                );
            }
        }
        else if (!TryParseHostPort(target, out _, out _))
        {
            throw new DomainValidationException(
                "TCP monitors require host:port format (or mock://...).",
                "Invalid synthetic monitor target"
            );
        }
    }

    private static bool TryParseHostPort(string input, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var trimmed = input.Trim();
        var lastColon = trimmed.LastIndexOf(':');
        if (lastColon <= 0 || lastColon == trimmed.Length - 1)
        {
            return false;
        }

        host = trimmed[..lastColon].Trim('[', ']');
        return !string.IsNullOrWhiteSpace(host)
            && int.TryParse(trimmed[(lastColon + 1)..], out port)
            && port is > 0 and <= 65535;
    }

    private static SyntheticMonitorSummaryDto ToSummaryDto(
        SyntheticMonitor m,
        IReadOnlyList<SyntheticCheckResult> recent24h
    )
    {
        double? uptime =
            recent24h.Count > 0
                ? Math.Round(
                    recent24h.Count(c => c.Status != SyntheticCheckStatus.Down)
                        * 100.0
                        / recent24h.Count,
                    2
                )
                : null;
        int? sslDaysRemaining = m.SslExpiresAt.HasValue
            ? (int)
                Math.Round(
                    (m.SslExpiresAt.Value - DateTimeOffset.UtcNow).TotalDays,
                    MidpointRounding.AwayFromZero
                )
            : null;

        var recentPoints = recent24h
            .OrderByDescending(c => c.Timestamp)
            .Take(48)
            .OrderBy(c => c.Timestamp)
            .Select(ToPointDto)
            .ToList();

        return new SyntheticMonitorSummaryDto(
            m.Id,
            m.ApplicationId,
            m.Application?.Name,
            m.Name,
            m.MonitorType,
            m.TargetUrlOrHost,
            m.ExpectedStatusCode,
            m.ExpectedBodySubstring,
            m.IntervalSeconds,
            m.TimeoutSeconds,
            m.SslWarningDays,
            m.IsEnabled,
            m.LastStatus,
            m.LastCheckedAt,
            m.LastLatencyMs,
            m.LastStatusCode,
            m.LastError,
            m.SslExpiresAt,
            sslDaysRemaining,
            m.ConsecutiveFailures,
            uptime,
            recentPoints,
            m.CreatedAt,
            m.ModifiedAt
        );
    }

    private static SyntheticCheckPointDto ToPointDto(SyntheticCheckResult r) =>
        new(
            r.Timestamp,
            r.Status,
            r.StatusCode,
            r.LatencyMs,
            r.ErrorMessage,
            r.SslExpiresAt,
            r.SslDaysRemaining
        );

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
