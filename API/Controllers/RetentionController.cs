using App.Core.Retention;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("retention")]
[Authorize]
public sealed class RetentionController(IRetentionService retentionService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(StorageInspectionDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStorageInspection(CancellationToken cancellationToken)
    {
        var inspection = await retentionService.GetStorageInspectionAsync(cancellationToken);
        return Ok(inspection);
    }

    [HttpPut]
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
    [ProducesResponseType(typeof(RetentionPurgeResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> PurgeExpired(CancellationToken cancellationToken)
    {
        var result = await retentionService.PurgeExpiredAsync(cancellationToken);
        return Ok(result);
    }
}
