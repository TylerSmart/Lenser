using System.Text.Json;
using App.API.Http;
using App.Core.Exceptions;
using App.Core.Ingestion;
using App.Core.SourceMaps;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("sourcemaps")]
[Authorize]
public sealed class SourceMapsController(
    ISourceMapService sourceMapService,
    IIngestionService ingestionService,
    IAuthorizationService authorizationService
) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SourceMapArtifactDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSourceMaps(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        CancellationToken cancellationToken
    )
    {
        var items = await sourceMapService.GetSourceMapsAsync(
            applicationId,
            applicationIds,
            cancellationToken
        );
        return Ok(items);
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    [ProducesResponseType(typeof(SourceMapArtifactDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadSourceMap(CancellationToken cancellationToken)
    {
        Guid? keyAppId = null;
        if (User.Identity?.IsAuthenticated == true)
        {
            var authResult = await authorizationService.AuthorizeAsync(
                User,
                null,
                App.API
                    .Authentication
                    .AuthenticationServiceCollectionExtensions
                    .AdminAuthorizationPolicy
            );
            if (!authResult.Succeeded)
            {
                return Forbid();
            }
        }
        else
        {
            var rawKey = IngestController.ResolveIngestionKey(Request);
            keyAppId = await ingestionService.ValidateKeyAndGetApplicationIdAsync(
                rawKey,
                cancellationToken
            );
        }

        UploadSourceMapRequest? payload;
        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync(cancellationToken);
            var appVersion = form["appVersion"].FirstOrDefault() ?? string.Empty;
            var minifiedFilePath = form["minifiedFilePath"].FirstOrDefault() ?? string.Empty;
            var appIdRaw = form["applicationId"].FirstOrDefault();

            Guid appId;
            if (Guid.TryParse(appIdRaw, out var parsedAppId))
            {
                appId = parsedAppId;
            }
            else if (keyAppId.HasValue)
            {
                appId = keyAppId.Value;
            }
            else
            {
                throw new DomainValidationException(
                    "applicationId is required.",
                    "Missing applicationId"
                );
            }

            string mapJson;
            var file = form.Files.GetFile("file");
            if (file is not null)
            {
                using var reader = new StreamReader(file.OpenReadStream());
                mapJson = await reader.ReadToEndAsync(cancellationToken);
                if (string.IsNullOrWhiteSpace(minifiedFilePath))
                {
                    minifiedFilePath = file.FileName.EndsWith(
                        ".map",
                        StringComparison.OrdinalIgnoreCase
                    )
                        ? file.FileName[..^4]
                        : file.FileName;
                }
            }
            else
            {
                mapJson = form["sourceMapJson"].FirstOrDefault() ?? string.Empty;
            }

            payload = new UploadSourceMapRequest(appId, appVersion, minifiedFilePath, mapJson);
        }
        else
        {
            payload = await JsonSerializer.DeserializeAsync<UploadSourceMapRequest>(
                Request.Body,
                JsonOptions,
                cancellationToken
            );
            if (payload is null)
            {
                throw new DomainValidationException("Invalid source map payload.");
            }
        }

        if (keyAppId.HasValue && payload.ApplicationId != keyAppId.Value)
        {
            throw new ForbiddenException(
                "Ingestion key does not belong to the requested application."
            );
        }

        var created = await sourceMapService.UploadSourceMapAsync(payload, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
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
    public async Task<IActionResult> DeleteSourceMap(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await sourceMapService.DeleteSourceMapAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }
}
