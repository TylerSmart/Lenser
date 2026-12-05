using App.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("security")]
[Authorize]
public sealed class SecurityController(ISecurityRadarService securityRadarService) : ControllerBase
{
    [HttpGet("radar")]
    [ProducesResponseType(typeof(SecurityRadarOverviewDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRadarOverview(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        [FromQuery] int windowMinutes = 1440,
        CancellationToken cancellationToken = default
    )
    {
        var overview = await securityRadarService.GetRadarOverviewAsync(
            applicationId,
            windowMinutes,
            applicationIds,
            cancellationToken
        );
        return Ok(overview);
    }
}
