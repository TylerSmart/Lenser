using App.API.Http;
using App.Core.Synthetics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ApiAuth = App.API.Authentication.AuthenticationServiceCollectionExtensions;

namespace App.API.Controllers;

[ApiController]
[Route("synthetics")]
[Authorize]
public sealed class SyntheticsController(ISyntheticMonitorService syntheticMonitorService)
    : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(
        typeof(IReadOnlyList<SyntheticMonitorSummaryDto>),
        StatusCodes.Status200OK
    )]
    public async Task<IActionResult> GetMonitors(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        CancellationToken cancellationToken = default
    )
    {
        var monitors = await syntheticMonitorService.GetMonitorsAsync(
            applicationId,
            applicationIds,
            cancellationToken
        );
        return Ok(monitors);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SyntheticMonitorDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMonitorDetail(
        Guid id,
        [FromQuery] int historyHours = 24,
        CancellationToken cancellationToken = default
    )
    {
        var detail = await syntheticMonitorService.GetMonitorDetailAsync(
            id,
            historyHours,
            cancellationToken
        );
        return detail is not null ? Ok(detail) : NotFound();
    }

    [HttpPost]
    [Authorize(Policy = ApiAuth.AdminAuthorizationPolicy)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(SyntheticMonitorSummaryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateMonitor(
        [FromBody] CreateSyntheticMonitorRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await syntheticMonitorService.CreateMonitorAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetMonitorDetail), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = ApiAuth.AdminAuthorizationPolicy)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(SyntheticMonitorSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateMonitor(
        Guid id,
        [FromBody] UpdateSyntheticMonitorRequest request,
        CancellationToken cancellationToken
    )
    {
        var updated = await syntheticMonitorService.UpdateMonitorAsync(
            id,
            request,
            cancellationToken
        );
        return Ok(updated);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = ApiAuth.AdminAuthorizationPolicy)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteMonitor(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await syntheticMonitorService.DeleteMonitorAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpPost("{id:guid}/check")]
    [Authorize(Policy = ApiAuth.OperatorOrAdminAuthorizationPolicy)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(SyntheticCheckPointDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RunCheckNow(Guid id, CancellationToken cancellationToken)
    {
        var point = await syntheticMonitorService.RunCheckAsync(id, cancellationToken);
        return Ok(point);
    }
}
