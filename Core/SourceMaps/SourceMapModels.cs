using System.ComponentModel.DataAnnotations;

namespace App.Core.SourceMaps;

public sealed record ResolvedStackFrameDto(
    string RawFrame,
    string? FunctionName,
    string? FilePath,
    int? LineNumber,
    int? ColumnNumber,
    bool IsResolved,
    bool IsInApp,
    IReadOnlyList<string>? PreContext = null,
    string? ContextLine = null,
    IReadOnlyList<string>? PostContext = null
);

public sealed record SourceMapArtifactDto(
    Guid Id,
    Guid ApplicationId,
    string ApplicationName,
    string AppVersion,
    string MinifiedFilePath,
    string Sha256Hash,
    long FileSizeBytes,
    DateTimeOffset UploadedAt
);

public sealed record UploadSourceMapRequest(
    [Required] Guid ApplicationId,
    [Required, MaxLength(100)] string AppVersion,
    [Required, MaxLength(500)] string MinifiedFilePath,
    [Required] string SourceMapJson
);
