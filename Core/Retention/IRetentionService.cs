namespace App.Core.Retention;

public interface IRetentionService
{
    Task<StorageInspectionDto> GetStorageInspectionAsync(
        CancellationToken cancellationToken = default
    );

    Task<RetentionSettingsDto> UpdateGlobalSettingsAsync(
        UpdateRetentionSettingsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<RetentionPurgeResultDto> PurgeExpiredAsync(
        CancellationToken cancellationToken = default,
        TimeSpan? maxDuration = null
    );
}
