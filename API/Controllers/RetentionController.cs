using App.API.Http;
using App.Core.Retention;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("retention")]
[Authorize]
public sealed class RetentionController(
    IRetentionService retentionService,
    IHostApplicationLifetime appLifetime
) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(StorageInspectionDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStorageInspection(CancellationToken cancellationToken)
    {
        var inspection = await retentionService.GetStorageInspectionAsync(cancellationToken);
        return Ok(inspection);
    }

    [HttpPut]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(RetentionSettingsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateGlobalSettings(
        [FromBody] UpdateRetentionSettingsRequest request,
        CancellationToken cancellationToken
    )
    {
        var updated = await retentionService.UpdateGlobalSettingsAsync(request, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("purge")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(RetentionPurgeResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> PurgeExpired(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await retentionService.PurgeExpiredAsync(
            appLifetime.ApplicationStopping,
            TimeSpan.FromSeconds(45)
        );
        return Ok(result);
    }
}
