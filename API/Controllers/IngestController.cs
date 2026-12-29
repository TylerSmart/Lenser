using App.API.Http;
using App.Core.Ingestion;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("ingest")]
[AllowAnonymous]
[EnableCors("LenserIngestCors")]
public sealed class IngestController(IIngestionService ingestionService) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.TelemetryIngest)]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [ProducesResponseType(typeof(IngestBatchResultDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> IngestBatch(
        [FromBody] IngestBatchRequest request,
        CancellationToken cancellationToken
    )
    {
        using var _ = TylerSmart.Lenser.Protocol.LenserSuppressionScope.Begin();
        var rawKey = ResolveIngestionKey(Request);
        var origin = Request.Headers.Origin.FirstOrDefault();
        var clientIp = ResolveClientIp(HttpContext);

        var result = await ingestionService.IngestWithKeyAsync(
            rawKey,
            origin,
            clientIp,
            request,
            cancellationToken
        );

        return Accepted(result);
    }

    internal static string? ResolveIngestionKey(HttpRequest request)
    {
        var headerKey = request.Headers["X-Lenser-Key"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(headerKey))
        {
            return headerKey.Trim();
        }

        var auth = request.Headers.Authorization.FirstOrDefault();
        if (
            !string.IsNullOrWhiteSpace(auth)
            && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        )
        {
            return auth["Bearer ".Length..].Trim();
        }

        return null;
    }

    internal static string? ResolveClientIp(HttpContext context)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp is not null)
        {
            var normalized = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
            return normalized.ToString();
        }

        var cfIp = context.Request.Headers["CF-Connecting-IP"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(cfIp))
        {
            return cfIp.Trim();
        }

        var xff = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(xff))
        {
            var first = xff.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(first))
            {
                return first;
            }
        }

        return null;
    }
}
