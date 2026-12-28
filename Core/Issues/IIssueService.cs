using App.Core.Common;

namespace App.Core.Issues;

public interface IIssueService
{
    Task<PagedResultDto<ExceptionIssueSummaryDto>> SearchIssuesAsync(
        IssueSearchQuery query,
        CancellationToken cancellationToken = default
    );

    Task<ExceptionIssueDetailDto?> GetIssueDetailAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<ExceptionIssueSummaryDto> UpdateIssueStatusAsync(
        Guid id,
        UpdateIssueStatusRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BulkIssueStatusResultDto> BulkUpdateStatusAsync(
        BulkUpdateIssueStatusRequest request,
        CancellationToken cancellationToken = default
    );
}
