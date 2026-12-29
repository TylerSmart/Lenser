using App.Core.Observability;

namespace App.Core.Hosts;

public interface IHostService
{
    Task<IReadOnlyList<HostNodeSummaryDto>> GetHostsAsync(
        Guid? applicationId = null,
        HostRole? role = null,
        bool onlineOnly = false,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    );

    Task<HostNodeDetailDto?> GetHostDetailAsync(
        Guid id,
        int windowMinutes = 60,
        int? bucketMinutes = null,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteHostAsync(Guid id, CancellationToken cancellationToken = default);

    Task<HostPruneResultDto> PruneOfflineHostsAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    );

    Task<AssignPhysicalHostResultDto> AssignPhysicalHostAsync(
        AssignPhysicalHostRequest request,
        CancellationToken cancellationToken = default
    );
}
