using App.Core.Observability;

namespace App.Core.Applications;

public interface IApplicationService
{
    Task<IReadOnlyList<ApplicationDto>> GetApplicationsAsync(
        ApplicationEnvironment? environment = null,
        CancellationToken cancellationToken = default
    );

    Task<ApplicationDto?> GetApplicationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<ApplicationDto> CreateApplicationAsync(
        CreateApplicationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ApplicationDto> UpdateApplicationAsync(
        Guid id,
        UpdateApplicationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteApplicationAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IngestionKeyDto>> GetIngestionKeysAsync(
        Guid applicationId,
        CancellationToken cancellationToken = default
    );

    Task<CreatedIngestionKeyDto> CreateIngestionKeyAsync(
        Guid applicationId,
        CreateIngestionKeyRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IngestionKeyDto> RevokeIngestionKeyAsync(
        Guid applicationId,
        Guid keyId,
        CancellationToken cancellationToken = default
    );

    Task<Guid> EnsureSystemSelfMonitorSeededAsync(
        ApplicationEnvironment environment,
        CancellationToken cancellationToken = default
    );
}
