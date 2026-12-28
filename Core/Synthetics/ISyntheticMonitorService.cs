namespace App.Core.Synthetics;

public interface ISyntheticMonitorService
{
    Task<IReadOnlyList<SyntheticMonitorSummaryDto>> GetMonitorsAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    );

    Task<SyntheticMonitorDetailDto?> GetMonitorDetailAsync(
        Guid id,
        int historyHours = 24,
        CancellationToken cancellationToken = default
    );

    Task<SyntheticMonitorSummaryDto> CreateMonitorAsync(
        CreateSyntheticMonitorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SyntheticMonitorSummaryDto> UpdateMonitorAsync(
        Guid id,
        UpdateSyntheticMonitorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteMonitorAsync(Guid id, CancellationToken cancellationToken = default);

    Task<SyntheticCheckPointDto> RunCheckAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<int> RunDueChecksAsync(CancellationToken cancellationToken = default);
}
