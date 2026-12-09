using App.API.Http;
using App.Core.Applications;
using App.Core.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("applications")]
[Authorize]
public sealed class ApplicationsController(IApplicationService applicationService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ApplicationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetApplications(
        [FromQuery] ApplicationEnvironment? environment,
        CancellationToken cancellationToken
    )
    {
        var apps = await applicationService.GetApplicationsAsync(environment, cancellationToken);
        return Ok(apps);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApplicationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationById(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var app = await applicationService.GetApplicationByIdAsync(id, cancellationToken);
        return app is not null ? Ok(app) : NotFound();
    }

    [HttpPost]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ApplicationDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateApplication(
        [FromBody] CreateApplicationRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await applicationService.CreateApplicationAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetApplicationById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ApplicationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateApplication(
        Guid id,
        [FromBody] UpdateApplicationRequest request,
        CancellationToken cancellationToken
    )
    {
        var updated = await applicationService.UpdateApplicationAsync(
            id,
            request,
            cancellationToken
        );
        return Ok(updated);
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
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteApplication(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await applicationService.DeleteApplicationAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpGet("{id:guid}/keys")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [ProducesResponseType(typeof(IReadOnlyList<IngestionKeyDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetIngestionKeys(Guid id, CancellationToken cancellationToken)
    {
        var keys = await applicationService.GetIngestionKeysAsync(id, cancellationToken);
        return Ok(keys);
    }

    [HttpPost("{id:guid}/keys")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(CreatedIngestionKeyDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateIngestionKey(
        Guid id,
        [FromBody] CreateIngestionKeyRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await applicationService.CreateIngestionKeyAsync(
            id,
            request,
            cancellationToken
        );
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("{id:guid}/keys/{keyId:guid}/revoke")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(IngestionKeyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeIngestionKey(
        Guid id,
        Guid keyId,
        CancellationToken cancellationToken
    )
    {
        var revoked = await applicationService.RevokeIngestionKeyAsync(
            id,
            keyId,
            cancellationToken
        );
        return Ok(revoked);
    }
}
