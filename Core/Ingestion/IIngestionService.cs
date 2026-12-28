namespace App.Core.Ingestion;

public interface IIngestionService
{
    Task<IngestBatchResultDto> IngestWithKeyAsync(
        string? rawKey,
        string? originHeader,
        string? fallbackClientIp,
        IngestBatchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IngestBatchResultDto> IngestSelfMonitorBatchAsync(
        IngestBatchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IngestBatchResultDto> IngestForApplicationAsync(
        Guid applicationId,
        IngestBatchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<Guid> ValidateKeyAndGetApplicationIdAsync(
        string? rawKey,
        CancellationToken cancellationToken = default
    );
}
