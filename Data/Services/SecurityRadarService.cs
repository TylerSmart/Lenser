using App.Core.Applications;
using App.Core.Observability;
using App.Core.Security;
using App.Core.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class SecurityRadarService(AppDbContext dbContext) : ISecurityRadarService
{
    public async Task<SecurityRadarOverviewDto> GetRadarOverviewAsync(
        Guid? applicationId = null,
        int windowMinutes = 1440,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var clampedWindow = Math.Clamp(windowMinutes, 5, 60 * 24 * 90);
        var since = DateTimeOffset.UtcNow.AddMinutes(-clampedWindow);
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);

        var query = dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r => r.Timestamp >= since && r.ThreatTags != ThreatTagFlags.None);

        if (filterIds is { Count: > 0 })
        {
            query = query.Where(r => filterIds.Contains(r.ApplicationId));
        }

        var rows = await query
            .OrderByDescending(r => r.Timestamp)
            .Take(2000)
            .Select(r => new
            {
                r.Id,
                r.TraceId,
                r.SpanId,
                r.ApplicationId,
                ApplicationName = r.Application.Name,
                r.Timestamp,
                r.Method,
                r.RouteTemplate,
                r.Path,
                r.QueryString,
                r.StatusCode,
                r.DurationMs,
                r.ClientIp,
                r.ThreatTags,
            })
            .ToListAsync(cancellationToken);

        var totalThreats = rows.Count;
        var exploitProbes = rows.LongCount(r => (r.ThreatTags & ~ThreatTagFlags.AuthFailure) != 0);
        var authFailures = rows.LongCount(r => (r.ThreatTags & ThreatTagFlags.AuthFailure) != 0);

        var tagCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            foreach (var tagName in ThreatTagClassifier.ToTagNames(row.ThreatTags))
            {
                tagCounts[tagName] = tagCounts.GetValueOrDefault(tagName) + 1;
            }
        }

        var tagBreakdown = tagCounts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new SecurityTagBreakdownDto(kv.Key, kv.Value))
            .ToList();

        var ipGroups = rows.GroupBy(r =>
                string.IsNullOrWhiteSpace(r.ClientIp) ? "unknown" : r.ClientIp!
            )
            .Select(g =>
            {
                var combined = ThreatTagFlags.None;
                foreach (var item in g)
                {
                    combined |= item.ThreatTags;
                }

                var latest = g.OrderByDescending(x => x.Timestamp).First();
                return new SecurityOffendingIpDto(
                    ClientIp: g.Key,
                    ProbeCount: g.LongCount(),
                    AuthFailureCount: g.LongCount(x =>
                        (x.ThreatTags & ThreatTagFlags.AuthFailure) != 0
                    ),
                    ThreatTags: ThreatTagClassifier.ToTagNames(combined),
                    LastSeenAt: latest.Timestamp,
                    SamplePath: latest.Path,
                    SampleTraceId: latest.TraceId
                );
            })
            .OrderByDescending(x => x.ProbeCount)
            .ThenByDescending(x => x.LastSeenAt)
            .Take(15)
            .ToList();

        var targetedPaths = rows.GroupBy(r => r.Path)
            .Select(g =>
            {
                var combined = ThreatTagFlags.None;
                foreach (var item in g)
                {
                    combined |= item.ThreatTags;
                }

                var latest = g.OrderByDescending(x => x.Timestamp).First();
                return new SecurityTargetedPathDto(
                    Path: g.Key,
                    HitCount: g.LongCount(),
                    LastStatusCode: latest.StatusCode,
                    ThreatTags: ThreatTagClassifier.ToTagNames(combined)
                );
            })
            .OrderByDescending(p => p.HitCount)
            .Take(15)
            .ToList();

        var recent = rows.Take(20)
            .Select(r => new InboundRequestSummaryDto(
                r.Id,
                r.TraceId,
                r.SpanId,
                r.ApplicationId,
                r.ApplicationName,
                r.Timestamp,
                r.Method,
                r.RouteTemplate,
                r.Path,
                r.QueryString,
                r.StatusCode,
                r.DurationMs,
                r.ClientIp,
                r.ThreatTags,
                ThreatTagClassifier.ToTagNames(r.ThreatTags)
            ))
            .ToList();

        var distinctIps = rows.Select(r =>
                string.IsNullOrWhiteSpace(r.ClientIp) ? "unknown" : r.ClientIp!
            )
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        return new SecurityRadarOverviewDto(
            clampedWindow,
            totalThreats,
            exploitProbes,
            authFailures,
            distinctIps,
            tagBreakdown,
            ipGroups,
            targetedPaths,
            recent
        );
    }
}
