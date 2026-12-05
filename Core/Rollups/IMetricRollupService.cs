namespace App.Core.Rollups;

public interface IMetricRollupService
{
    Task<int> RefreshRollupsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default
    );
}
