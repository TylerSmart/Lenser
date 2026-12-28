using App.API.Http;
using App.Core.Common;
using App.Core.Issues;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("issues")]
[Authorize]
public sealed class IssuesController(IIssueService issueService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(
        typeof(PagedResultDto<ExceptionIssueSummaryDto>),
        StatusCodes.Status200OK
    )]
    public async Task<IActionResult> SearchIssues(
        [FromQuery] IssueSearchQuery query,
        CancellationToken cancellationToken
    )
    {
        var result = await issueService.SearchIssuesAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ExceptionIssueDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetIssueDetail(Guid id, CancellationToken cancellationToken)
    {
        var detail = await issueService.GetIssueDetailAsync(id, cancellationToken);
        return detail is not null ? Ok(detail) : NotFound();
    }

    [HttpPatch("{id:guid}/status")]
    [HttpPut("{id:guid}/status")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ExceptionIssueSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateIssueStatus(
        Guid id,
        [FromBody] UpdateIssueStatusRequest request,
        CancellationToken cancellationToken
    )
    {
        var updated = await issueService.UpdateIssueStatusAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("bulk-status")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BulkIssueStatusResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> BulkUpdateStatus(
        [FromBody] BulkUpdateIssueStatusRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await issueService.BulkUpdateStatusAsync(request, cancellationToken);
        return Ok(result);
    }
}
