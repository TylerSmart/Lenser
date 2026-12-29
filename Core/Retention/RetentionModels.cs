using System.ComponentModel.DataAnnotations;

namespace App.Core.Retention;

public sealed record RetentionSettingsDto(
    int LogRetentionDays,
    int RequestRetentionDays,
    int IssueRetentionDays,
    DateTimeOffset? LastPurgeAt,
    long LastPurgeDeletedRows
);

public sealed record UpdateRetentionSettingsRequest(
    [Range(1, 3650)] int LogRetentionDays,
    [Range(1, 3650)] int RequestRetentionDays,
    [Range(1, 3650)] int IssueRetentionDays
);

public sealed record TableStorageStatDto(
    string TableName,
    string Category,
    long TotalRows,
    long ExpiredRows,
    string RetentionPolicySummary,
    long? EstimatedSizeBytes = null
);

public sealed record ApplicationRetentionOverrideDto(
    Guid ApplicationId,
    string ApplicationName,
    int? LogRetentionDays,
    int? RequestRetentionDays,
    int? IssueRetentionDays
);

public sealed record StorageInspectionDto(
    RetentionSettingsDto GlobalSettings,
    long TotalTelemetryRows,
    long TotalExpiredRows,
    IReadOnlyList<TableStorageStatDto> Tables,
    IReadOnlyList<ApplicationRetentionOverrideDto> ApplicationOverrides,
    long? TotalDatabaseSizeBytes = null,
    long SourceMapDiskBytes = 0,
    int SourceMapArtifactCount = 0,
    int ExpiredSourceMapCount = 0
);

public sealed record RetentionPurgeResultDto(
    long DeletedLogs,
    long DeletedSpans,
    long DeletedRequests,
    long TotalDeleted,
    DateTimeOffset PurgedAt,
    bool HasMoreExpired = false
);
