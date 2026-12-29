using App.API.Http;
using App.Core.Hosts;
using App.Core.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("hosts")]
[Authorize]
public sealed class HostsController(IHostService hostService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<HostNodeSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHosts(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        [FromQuery] HostRole? role,
        [FromQuery] bool onlineOnly = false,
        CancellationToken cancellationToken = default
    )
    {
        var hosts = await hostService.GetHostsAsync(
            applicationId,
            role,
            onlineOnly,
            applicationIds,
            cancellationToken
        );
        return Ok(hosts);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(HostNodeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetHostById(
        Guid id,
        [FromQuery] int windowMinutes = 60,
        [FromQuery] int? bucketMinutes = null,
        CancellationToken cancellationToken = default
    )
    {
        var host = await hostService.GetHostDetailAsync(
            id,
            windowMinutes,
            bucketMinutes,
            cancellationToken
        );
        return host is not null ? Ok(host) : NotFound();
    }

    [HttpDelete("{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteHost(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await hostService.DeleteHostAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpPost("prune-offline")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(HostPruneResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> PruneOfflineHosts(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        CancellationToken cancellationToken = default
    )
    {
        var result = await hostService.PruneOfflineHostsAsync(
            applicationId,
            applicationIds,
            cancellationToken
        );
        return Ok(result);
    }

    [HttpPut("physical-host")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AssignPhysicalHostResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignPhysicalHost(
        [FromBody] AssignPhysicalHostRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var result = await hostService.AssignPhysicalHostAsync(request, cancellationToken);
        return Ok(result);
    }
}
