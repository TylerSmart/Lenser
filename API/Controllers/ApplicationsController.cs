using System.Text.Json;
using App.API.Http;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("applications")]
[Authorize]
public sealed class ApplicationsController(
    IApplicationService applicationService,
    IIngestionService ingestionService
) : ControllerBase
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

    [HttpPost("{id:guid}/test-telemetry")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(TestTelemetryResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendTestTelemetry(Guid id, CancellationToken cancellationToken)
    {
        var app =
            await applicationService.GetApplicationByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException($"Application '{id}' was not found.");

        var traceId = W3cTraceHelper.NewTraceId();
        var rootSpanId = W3cTraceHelper.NewSpanId();
        var sqlSpanId = W3cTraceHelper.NewSpanId();
        var httpSpanId = W3cTraceHelper.NewSpanId();
        var startedAt = DateTimeOffset.UtcNow.AddMilliseconds(-65);

        var batch = new IngestBatchRequest(
            AppVersion: "1.0.0-smoke",
            Requests:
            [
                new IngestInboundRequestItem(
                    TraceId: traceId,
                    SpanId: rootSpanId,
                    ParentSpanId: null,
                    Timestamp: startedAt,
                    Method: "GET",
                    RouteTemplate: "/api/test/lenser-smoke",
                    Path: "/api/test/lenser-smoke",
                    QueryString: "?source=onboarding",
                    StatusCode: 200,
                    DurationMs: 64.2,
                    ClientIp: IngestController.ResolveClientIp(HttpContext) ?? "127.0.0.1",
                    UserAgent: "Lenser-Onboarding-Smoke/1.0"
                ),
            ],
            Spans:
            [
                new IngestDependencySpanItem(
                    TraceId: traceId,
                    SpanId: sqlSpanId,
                    ParentSpanId: rootSpanId,
                    SpanKind: DependencySpanKind.EfCoreSql,
                    Target: "AppDbContext",
                    OperationName: "SELECT Orders",
                    DurationMs: 14.8,
                    StatusCode: null,
                    Success: true,
                    MetadataJson: JsonSerializer.Serialize(
                        new
                        {
                            dbSystem = "sqlserver",
                            command = "SELECT TOP (10) [o].[Id], [o].[Status], [o].[TotalAmount] FROM [Orders] AS [o] WHERE [o].[Status] = @__status_0 ORDER BY [o].[CreatedAt] DESC",
                        }
                    ),
                    Timestamp: startedAt.AddMilliseconds(8)
                ),
                new IngestDependencySpanItem(
                    TraceId: traceId,
                    SpanId: httpSpanId,
                    ParentSpanId: rootSpanId,
                    SpanKind: DependencySpanKind.HttpClient,
                    Target: "payments.internal",
                    OperationName: "POST /v1/authorize",
                    DurationMs: 24.5,
                    StatusCode: 200,
                    Success: true,
                    MetadataJson: JsonSerializer.Serialize(
                        new { url = "https://payments.internal/v1/authorize", method = "POST" }
                    ),
                    Timestamp: startedAt.AddMilliseconds(28)
                ),
            ],
            Logs:
            [
                new IngestLogEntryItem(
                    SourceRole: TelemetrySourceRole.DotNetApi,
                    Level: TelemetryLogLevel.Information,
                    Category: "Lenser.Onboarding",
                    Message: "Smoke test telemetry verified trace propagation and SQL span capture.",
                    MessageTemplate: "Smoke test telemetry verified {Feature} and {SpanCount} spans.",
                    PropertiesJson: JsonSerializer.Serialize(
                        new
                        {
                            Feature = "TracePropagation",
                            SpanCount = 2,
                            Environment = app.Environment.ToString(),
                        }
                    ),
                    TraceId: traceId,
                    SpanId: rootSpanId,
                    Timestamp: startedAt.AddMilliseconds(58)
                ),
            ]
        );

        var ingestResult = await ingestionService.IngestForApplicationAsync(
            id,
            batch,
            cancellationToken
        );

        return Ok(
            new TestTelemetryResultDto(
                id,
                traceId,
                ingestResult.AcceptedRequests,
                ingestResult.AcceptedSpans,
                ingestResult.AcceptedLogs
            )
        );
    }
}
