using App.Core.Observability;

namespace App.Core.Hosts;

public interface IHostService
{
    Task<IReadOnlyList<HostNodeSummaryDto>> GetHostsAsync(
        Guid? applicationId = null,
        HostRole? role = null,
        bool onlineOnly = false,
        CancellationToken cancellationToken = default
    );

    Task<HostNodeDetailDto?> GetHostDetailAsync(
        Guid id,
        int windowMinutes = 60,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteHostAsync(Guid id, CancellationToken cancellationToken = default);

    Task<HostPruneResultDto> PruneOfflineHostsAsync(
        Guid? applicationId = null,
        CancellationToken cancellationToken = default
    );
}
