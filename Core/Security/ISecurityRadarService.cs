namespace App.Core.Security;

public interface ISecurityRadarService
{
    Task<SecurityRadarOverviewDto> GetRadarOverviewAsync(
        Guid? applicationId = null,
        int windowMinutes = 1440,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    );
}
