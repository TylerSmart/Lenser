namespace App.Core.SourceMaps;

public interface ISourceMapService
{
    Task<SourceMapArtifactDto> UploadSourceMapAsync(
        UploadSourceMapRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SourceMapArtifactDto>> GetSourceMapsAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteSourceMapAsync(Guid id, CancellationToken cancellationToken = default);

    Task<(
        IReadOnlyList<ResolvedStackFrameDto> Frames,
        string? ResolvedFramesJson
    )> ResolveStackTraceAsync(
        Guid applicationId,
        string? appVersion,
        string? rawStackTrace,
        CancellationToken cancellationToken = default
    );
}
