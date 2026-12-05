using System.Text.RegularExpressions;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Observability;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed partial class ApplicationService(AppDbContext dbContext) : IApplicationService
{
    public async Task<IReadOnlyList<ApplicationDto>> GetApplicationsAsync(
        ApplicationEnvironment? environment = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.Applications.AsNoTracking();
        if (environment.HasValue)
        {
            query = query.Where(a => a.Environment == environment.Value);
        }

        var apps = await query
            .OrderByDescending(a => a.IsSystemSelfMonitor)
            .ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

        return await MapApplicationDtosAsync(apps, cancellationToken);
    }

    public async Task<ApplicationDto?> GetApplicationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var app = await dbContext
            .Applications.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

        if (app is null)
        {
            return null;
        }

        var mapped = await MapApplicationDtosAsync([app], cancellationToken);
        return mapped[0];
    }

    public async Task<ApplicationDto> CreateApplicationAsync(
        CreateApplicationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var trimmedName = request.Name.Trim();
        if (trimmedName.Length < 2)
        {
            throw new DomainValidationException(
                "Application name must be at least 2 characters.",
                "Invalid application name"
            );
        }

        var duplicateExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(
                a =>
                    a.Environment == request.Environment
                    && a.Name.ToLower() == trimmedName.ToLower(),
                cancellationToken
            );
        if (duplicateExists)
        {
            throw new ConflictException(
                $"An application named '{trimmedName}' already exists in {request.Environment}.",
                "Duplicate application"
            );
        }

        var slug = await GenerateUniqueSlugAsync(trimmedName, cancellationToken);

        var entity = new Application
        {
            Id = Guid.NewGuid(),
            Name = trimmedName,
            Slug = slug,
            Environment = request.Environment,
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim(),
            IsSystemSelfMonitor = false,
            LogRetentionDays = request.LogRetentionDays,
            RequestRetentionDays = request.RequestRetentionDays,
            IssueRetentionDays = request.IssueRetentionDays,
            HealthStatus = ApplicationHealthStatus.Healthy,
        };

        dbContext.Applications.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await MapApplicationDtosAsync([entity], cancellationToken))[0];
    }

    public async Task<ApplicationDto> UpdateApplicationAsync(
        Guid id,
        UpdateApplicationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.Applications.FirstOrDefaultAsync(a => a.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Application '{id}' was not found.");

        var trimmedName = request.Name.Trim();
        if (trimmedName.Length < 2)
        {
            throw new DomainValidationException(
                "Application name must be at least 2 characters.",
                "Invalid application name"
            );
        }

        var duplicateExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(
                a =>
                    a.Id != id
                    && a.Environment == request.Environment
                    && a.Name.ToLower() == trimmedName.ToLower(),
                cancellationToken
            );
        if (duplicateExists)
        {
            throw new ConflictException(
                $"An application named '{trimmedName}' already exists in {request.Environment}.",
                "Duplicate application"
            );
        }

        entity.Name = trimmedName;
        if (!entity.IsSystemSelfMonitor)
        {
            entity.Environment = request.Environment;
        }
        entity.Description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        entity.LogRetentionDays = request.LogRetentionDays;
        entity.RequestRetentionDays = request.RequestRetentionDays;
        entity.IssueRetentionDays = request.IssueRetentionDays;

        await dbContext.SaveChangesAsync(cancellationToken);
        return (await MapApplicationDtosAsync([entity], cancellationToken))[0];
    }

    public async Task<bool> DeleteApplicationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.Applications.FirstOrDefaultAsync(
            a => a.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.IsSystemSelfMonitor)
        {
            throw new DomainValidationException(
                "The built-in Lenser self-monitoring application cannot be deleted.",
                "Protected system application"
            );
        }

        // Clear ExceptionOccurrence, MetricSample, MetricRollup, AlarmIncident, and AlarmRule links before removing Application/InboundRequestEvents (NoAction FKs)
        if (dbContext.Database.IsRelational())
        {
            await dbContext
                .ExceptionOccurrences.Where(o => o.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .MetricSamples.Where(m => m.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .MetricRollups.Where(r => r.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmIncidents.Where(i => i.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmRules.Where(r => r.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
        }
        else
        {
            var occs = await dbContext
                .ExceptionOccurrences.Where(o => o.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (occs.Count > 0)
            {
                dbContext.ExceptionOccurrences.RemoveRange(occs);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var samples = await dbContext
                .MetricSamples.Where(m => m.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (samples.Count > 0)
            {
                dbContext.MetricSamples.RemoveRange(samples);
            }

            var rollups = await dbContext
                .MetricRollups.Where(r => r.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (rollups.Count > 0)
            {
                dbContext.MetricRollups.RemoveRange(rollups);
            }

            var incidents = await dbContext
                .AlarmIncidents.Where(i => i.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (incidents.Count > 0)
            {
                dbContext.AlarmIncidents.RemoveRange(incidents);
            }

            var rules = await dbContext
                .AlarmRules.Where(r => r.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (rules.Count > 0)
            {
                dbContext.AlarmRules.RemoveRange(rules);
            }
        }

        var hostNodeIds = await dbContext
            .HostNodes.Where(h => h.ApplicationId == id)
            .Select(h => h.Id)
            .ToListAsync(cancellationToken);

        if (hostNodeIds.Count > 0)
        {
            if (dbContext.Database.IsRelational())
            {
                await dbContext
                    .InboundRequestEvents.Where(r =>
                        r.HostNodeId.HasValue && hostNodeIds.Contains(r.HostNodeId.Value)
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(r => r.HostNodeId, (Guid?)null),
                        cancellationToken
                    );
                await dbContext
                    .LogEntries.Where(l =>
                        l.HostNodeId.HasValue && hostNodeIds.Contains(l.HostNodeId.Value)
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(l => l.HostNodeId, (Guid?)null),
                        cancellationToken
                    );
                await dbContext
                    .HostNodes.Where(h => h.ApplicationId == id)
                    .ExecuteDeleteAsync(cancellationToken);
            }
            else
            {
                var reqs = await dbContext
                    .InboundRequestEvents.Where(r =>
                        r.HostNodeId.HasValue && hostNodeIds.Contains(r.HostNodeId.Value)
                    )
                    .ToListAsync(cancellationToken);
                foreach (var req in reqs)
                {
                    req.HostNodeId = null;
                }

                var logs = await dbContext
                    .LogEntries.Where(l =>
                        l.HostNodeId.HasValue && hostNodeIds.Contains(l.HostNodeId.Value)
                    )
                    .ToListAsync(cancellationToken);
                foreach (var log in logs)
                {
                    log.HostNodeId = null;
                }

                var nodes = await dbContext
                    .HostNodes.Where(h => h.ApplicationId == id)
                    .ToListAsync(cancellationToken);
                dbContext.HostNodes.RemoveRange(nodes);
            }
        }

        dbContext.Applications.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<IngestionKeyDto>> GetIngestionKeysAsync(
        Guid applicationId,
        CancellationToken cancellationToken = default
    )
    {
        var appExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(a => a.Id == applicationId, cancellationToken);
        if (!appExists)
        {
            throw new NotFoundException($"Application '{applicationId}' was not found.");
        }

        return await dbContext
            .IngestionKeys.AsNoTracking()
            .Where(k => k.ApplicationId == applicationId)
            .OrderByDescending(k => k.CreatedAt)
            .Select(k => new IngestionKeyDto(
                k.Id,
                k.ApplicationId,
                k.Name,
                k.KeyType,
                k.KeyPrefix,
                k.AllowedOrigins,
                k.RateLimitRps,
                k.RevokedAt,
                k.LastUsedAt,
                k.CreatedAt
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<CreatedIngestionKeyDto> CreateIngestionKeyAsync(
        Guid applicationId,
        CreateIngestionKeyRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var appExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(a => a.Id == applicationId, cancellationToken);
        if (!appExists)
        {
            throw new NotFoundException($"Application '{applicationId}' was not found.");
        }

        var trimmedName = request.Name.Trim();
        if (trimmedName.Length < 2)
        {
            throw new DomainValidationException(
                "Ingestion key name must be at least 2 characters.",
                "Invalid key name"
            );
        }

        var generated = IngestionKeyGenerator.Generate();
        var entity = new IngestionKey
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            Name = trimmedName,
            KeyType = request.KeyType,
            KeyPrefix = generated.KeyPrefix,
            KeyHash = generated.KeyHash,
            AllowedOrigins = string.IsNullOrWhiteSpace(request.AllowedOrigins)
                ? null
                : request.AllowedOrigins.Trim(),
            RateLimitRps = request.RateLimitRps,
        };

        dbContext.IngestionKeys.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        var dto = new IngestionKeyDto(
            entity.Id,
            entity.ApplicationId,
            entity.Name,
            entity.KeyType,
            entity.KeyPrefix,
            entity.AllowedOrigins,
            entity.RateLimitRps,
            entity.RevokedAt,
            entity.LastUsedAt,
            entity.CreatedAt
        );
        return new CreatedIngestionKeyDto(dto, generated.PlaintextKey);
    }

    public async Task<IngestionKeyDto> RevokeIngestionKeyAsync(
        Guid applicationId,
        Guid keyId,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.IngestionKeys.FirstOrDefaultAsync(
                k => k.Id == keyId && k.ApplicationId == applicationId,
                cancellationToken
            ) ?? throw new NotFoundException($"Ingestion key '{keyId}' was not found.");

        entity.RevokedAt ??= DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        return new IngestionKeyDto(
            entity.Id,
            entity.ApplicationId,
            entity.Name,
            entity.KeyType,
            entity.KeyPrefix,
            entity.AllowedOrigins,
            entity.RateLimitRps,
            entity.RevokedAt,
            entity.LastUsedAt,
            entity.CreatedAt
        );
    }

    public async Task<Guid> EnsureSystemSelfMonitorSeededAsync(
        ApplicationEnvironment environment,
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var existing = await dbContext.Applications.FirstOrDefaultAsync(
            a => a.IsSystemSelfMonitor,
            cancellationToken
        );
        if (existing is not null)
        {
            return existing.Id;
        }

        var selfMonitor = new Application
        {
            Id = Guid.NewGuid(),
            Name = "Lenser",
            Slug = "lenser",
            Environment = environment,
            Description =
                "Built-in self-monitoring telemetry for this Lenser API and Angular SPA instance.",
            IsSystemSelfMonitor = true,
            HealthStatus = ApplicationHealthStatus.Healthy,
            LastSeenAt = DateTimeOffset.UtcNow,
        };

        dbContext.Applications.Add(selfMonitor);
        await dbContext.SaveChangesAsync(cancellationToken);

        return selfMonitor.Id;
    }

    private async Task<IReadOnlyList<ApplicationDto>> MapApplicationDtosAsync(
        IReadOnlyList<Application> apps,
        CancellationToken cancellationToken
    )
    {
        if (apps.Count == 0)
        {
            return [];
        }

        var appIds = apps.Select(a => a.Id).ToList();
        var windowStart = DateTimeOffset.UtcNow.AddHours(-24);

        var activeKeysByApp = await dbContext
            .IngestionKeys.AsNoTracking()
            .Where(k => appIds.Contains(k.ApplicationId) && k.RevokedAt == null)
            .GroupBy(k => k.ApplicationId)
            .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Count, cancellationToken);

        var recentRequests = await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r => appIds.Contains(r.ApplicationId) && r.Timestamp >= windowStart)
            .Select(r => new
            {
                r.ApplicationId,
                r.StatusCode,
                r.DurationMs,
            })
            .ToListAsync(cancellationToken);

        var statsByApp = recentRequests
            .GroupBy(r => r.ApplicationId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var durations = g.Select(x => x.DurationMs).OrderBy(d => d).ToList();
                    var count = durations.Count;
                    var errors = g.LongCount(x => x.StatusCode >= 500);
                    var avg = count > 0 ? Math.Round(durations.Average(), 2) : 0;
                    var p95 = count > 0 ? Math.Round(ComputePercentile(durations, 0.95), 2) : 0;
                    return (Count: (long)count, Errors: errors, Avg: avg, P95: p95);
                }
            );

        return apps.Select(a =>
            {
                var keyCount = activeKeysByApp.GetValueOrDefault(a.Id, 0);
                var stats = statsByApp.GetValueOrDefault(a.Id);
                return new ApplicationDto(
                    a.Id,
                    a.Name,
                    a.Slug,
                    a.Environment,
                    a.Description,
                    a.IsSystemSelfMonitor,
                    a.LogRetentionDays,
                    a.RequestRetentionDays,
                    a.IssueRetentionDays,
                    a.LastSeenAt,
                    a.HealthStatus,
                    keyCount,
                    stats.Count,
                    stats.Errors,
                    stats.Avg,
                    stats.P95,
                    a.CreatedAt,
                    a.ModifiedAt
                );
            })
            .ToList();
    }

    private async Task<string> GenerateUniqueSlugAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        var baseSlug = NonSlugCharRegex().Replace(name.ToLowerInvariant(), "-").Trim('-');
        if (string.IsNullOrEmpty(baseSlug))
        {
            baseSlug = "app";
        }

        if (baseSlug.Length > 120)
        {
            baseSlug = baseSlug[..120].TrimEnd('-');
        }

        var candidate = baseSlug;
        var suffix = 2;
        while (
            await dbContext
                .Applications.AsNoTracking()
                .AnyAsync(a => a.Slug == candidate, cancellationToken)
        )
        {
            candidate = $"{baseSlug}-{suffix}";
            suffix++;
        }

        return candidate;
    }

    internal static double ComputePercentile(IReadOnlyList<double> sortedValues, double percentile)
    {
        if (sortedValues.Count == 0)
        {
            return 0;
        }

        if (sortedValues.Count == 1)
        {
            return sortedValues[0];
        }

        var index = (int)Math.Ceiling(percentile * sortedValues.Count) - 1;
        return sortedValues[Math.Clamp(index, 0, sortedValues.Count - 1)];
    }

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex NonSlugCharRegex();
}
