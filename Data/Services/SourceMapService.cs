using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.SourceMaps;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace App.Data.Services;

public sealed class SourceMapService(
    AppDbContext dbContext,
    IConfiguration configuration,
    IMemoryCache? memoryCache = null
) : ISourceMapService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<
        Guid,
        ConcurrentDictionary<string, byte>
    > CacheKeysByApp = new();

    public async Task<SourceMapArtifactDto> UploadSourceMapAsync(
        UploadSourceMapRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var app =
            await dbContext
                .Applications.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == request.ApplicationId, cancellationToken)
            ?? throw new NotFoundException($"Application '{request.ApplicationId}' was not found.");

        var parsed = SourceMapResolver.ParseSourceMap(request.SourceMapJson);
        if (parsed is null)
        {
            throw new DomainValidationException(
                "Uploaded source map is not valid Source Map v3 JSON.",
                "Invalid source map"
            );
        }

        var normalizedKey = SourceMapResolver.NormalizeMinifiedFileKey(request.MinifiedFilePath);
        if (string.IsNullOrWhiteSpace(normalizedKey))
        {
            throw new DomainValidationException(
                "Minified file path cannot be empty.",
                "Invalid file path"
            );
        }

        var appVersion = request.AppVersion.Trim();
        if (
            string.IsNullOrWhiteSpace(appVersion)
            || appVersion is "." or ".."
            || appVersion.Contains("..", StringComparison.Ordinal)
            || appVersion.Contains('\0')
            || Path.IsPathRooted(appVersion)
            || normalizedKey.Contains("..", StringComparison.Ordinal)
            || normalizedKey.Contains('\0')
            || Path.IsPathRooted(normalizedKey)
        )
        {
            throw new DomainValidationException("Invalid source map path.", "Invalid file path");
        }

        var bytes = Encoding.UTF8.GetBytes(request.SourceMapJson);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));

        var storageRoot = ResolveStorageRoot();
        var targetDir = Path.Combine(
            storageRoot,
            app.Id.ToString("N"),
            SanitizePathSegment(appVersion)
        );
        var filePath = Path.Combine(targetDir, $"{SanitizePathSegment(normalizedKey)}.map");
        EnsureWithinStorageRoot(storageRoot, filePath);

        Directory.CreateDirectory(targetDir);
        await File.WriteAllBytesAsync(filePath, bytes, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var existing = await dbContext.SourceMapArtifacts.FirstOrDefaultAsync(
            s =>
                s.ApplicationId == app.Id
                && s.AppVersion == appVersion
                && s.MinifiedFilePath == normalizedKey,
            cancellationToken
        );

        if (existing is null)
        {
            existing = new SourceMapArtifact
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                AppVersion = appVersion,
                MinifiedFilePath = normalizedKey,
                Sha256Hash = sha256,
                FileSizeBytes = bytes.LongLength,
                StoragePath = filePath,
                UploadedAt = now,
            };
            dbContext.SourceMapArtifacts.Add(existing);
        }
        else
        {
            existing.Sha256Hash = sha256;
            existing.FileSizeBytes = bytes.LongLength;
            existing.StoragePath = filePath;
            existing.UploadedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        InvalidateAppCache(app.Id);

        // Retroactively re-resolve existing occurrences for this (ApplicationId, AppVersion)
        await ReResolveExistingOccurrencesAsync(app.Id, appVersion, cancellationToken);

        return new SourceMapArtifactDto(
            existing.Id,
            existing.ApplicationId,
            app.Name,
            existing.AppVersion,
            existing.MinifiedFilePath,
            existing.Sha256Hash,
            existing.FileSizeBytes,
            existing.UploadedAt
        );
    }

    public async Task<IReadOnlyList<SourceMapArtifactDto>> GetSourceMapsAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.SourceMapArtifacts.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);
        if (filterIds is { Count: > 0 })
        {
            query = query.Where(s => filterIds.Contains(s.ApplicationId));
        }

        return await query
            .OrderByDescending(s => s.UploadedAt)
            .Select(s => new SourceMapArtifactDto(
                s.Id,
                s.ApplicationId,
                s.Application.Name,
                s.AppVersion,
                s.MinifiedFilePath,
                s.Sha256Hash,
                s.FileSizeBytes,
                s.UploadedAt
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> DeleteSourceMapAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var artifact = await dbContext.SourceMapArtifacts.FirstOrDefaultAsync(
            s => s.Id == id,
            cancellationToken
        );
        if (artifact is null)
        {
            return false;
        }

        var storageRoot = ResolveStorageRoot();
        try
        {
            if (
                IsWithinStorageRoot(storageRoot, artifact.StoragePath)
                && File.Exists(artifact.StoragePath)
            )
            {
                File.Delete(artifact.StoragePath);
            }
        }
        catch
        {
            // Best-effort disk cleanup
        }

        dbContext.SourceMapArtifacts.Remove(artifact);
        await dbContext.SaveChangesAsync(cancellationToken);
        InvalidateAppCache(artifact.ApplicationId);
        return true;
    }

    public async Task<(
        IReadOnlyList<ResolvedStackFrameDto> Frames,
        string? ResolvedFramesJson
    )> ResolveStackTraceAsync(
        Guid applicationId,
        string? appVersion,
        string? rawStackTrace,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(rawStackTrace))
        {
            return ([], null);
        }

        var mapDict = await LoadParsedMapsAsync(applicationId, appVersion, cancellationToken);
        var frames = SourceMapResolver.ResolveFrames(rawStackTrace, mapDict);
        var json = frames.Count > 0 ? JsonSerializer.Serialize(frames, JsonOptions) : null;
        return (frames, json);
    }

    private async Task ReResolveExistingOccurrencesAsync(
        Guid applicationId,
        string appVersion,
        CancellationToken cancellationToken
    )
    {
        var occurrences = await dbContext
            .ExceptionOccurrences.Where(o =>
                o.ApplicationId == applicationId
                && o.AppVersion == appVersion
                && o.StackTrace != null
            )
            .OrderByDescending(o => o.Timestamp)
            .Take(200)
            .ToListAsync(cancellationToken);

        if (occurrences.Count == 0)
        {
            return;
        }

        var mapDict = await LoadParsedMapsAsync(applicationId, appVersion, cancellationToken);
        if (mapDict.Count == 0)
        {
            return;
        }

        foreach (var occ in occurrences)
        {
            var resolved = SourceMapResolver.ResolveFrames(occ.StackTrace, mapDict);
            if (resolved.Count > 0)
            {
                occ.ResolvedFramesJson = JsonSerializer.Serialize(resolved, JsonOptions);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<Dictionary<string, SourceMapResolver.ParsedSourceMap>> LoadParsedMapsAsync(
        Guid applicationId,
        string? appVersion,
        CancellationToken cancellationToken
    )
    {
        var versionKey = string.IsNullOrWhiteSpace(appVersion) ? "__all__" : appVersion.Trim();
        var cacheKey = $"lenser:sourcemaps:{applicationId:N}:{versionKey}";
        if (
            memoryCache is not null
            && memoryCache.TryGetValue<Dictionary<string, SourceMapResolver.ParsedSourceMap>>(
                cacheKey,
                out var cached
            )
            && cached is not null
        )
        {
            return cached;
        }

        var query = dbContext
            .SourceMapArtifacts.AsNoTracking()
            .Where(s => s.ApplicationId == applicationId);

        if (!string.IsNullOrWhiteSpace(appVersion))
        {
            var trimmed = appVersion.Trim();
            query = query.Where(s => s.AppVersion == trimmed);
        }

        var artifacts = await query
            .OrderByDescending(s => s.UploadedAt)
            .ToListAsync(cancellationToken);
        var result = new Dictionary<string, SourceMapResolver.ParsedSourceMap>(
            StringComparer.OrdinalIgnoreCase
        );

        var storageRoot = ResolveStorageRoot();
        foreach (var artifact in artifacts)
        {
            if (
                result.ContainsKey(artifact.MinifiedFilePath)
                || !IsWithinStorageRoot(storageRoot, artifact.StoragePath)
                || !File.Exists(artifact.StoragePath)
            )
            {
                continue;
            }

            try
            {
                var content = await File.ReadAllTextAsync(artifact.StoragePath, cancellationToken);
                var parsed = SourceMapResolver.ParseSourceMap(content);
                if (parsed is not null)
                {
                    result[artifact.MinifiedFilePath] = parsed;
                }
            }
            catch
            {
                // Skip unreadable artifact
            }
        }

        if (memoryCache is not null)
        {
            var keys = CacheKeysByApp.GetOrAdd(
                applicationId,
                _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal)
            );
            keys.TryAdd(cacheKey, 0);
            memoryCache.Set(
                cacheKey,
                result,
                new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(30) }
            );
        }

        return result;
    }

    private void InvalidateAppCache(Guid applicationId)
    {
        if (memoryCache is null || !CacheKeysByApp.TryGetValue(applicationId, out var keys))
        {
            return;
        }

        foreach (var key in keys.Keys)
        {
            memoryCache.Remove(key);
        }

        keys.Clear();
    }

    private string ResolveStorageRoot()
    {
        var configured = configuration["SourceMaps:StorageRoot"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return Directory.Exists("/data")
            ? "/data/sourcemaps"
            : Path.Combine(AppContext.BaseDirectory, "data", "sourcemaps");
    }

    private static void EnsureWithinStorageRoot(string storageRoot, string filePath)
    {
        if (!IsWithinStorageRoot(storageRoot, filePath))
        {
            throw new DomainValidationException("Invalid source map path.", "Invalid file path");
        }
    }

    private static bool IsWithinStorageRoot(string storageRoot, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var fullRoot =
            Path.GetFullPath(storageRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(filePath);
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string SanitizePathSegment(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = input
            .Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c)
            .ToArray();
        return new string(chars);
    }
}
