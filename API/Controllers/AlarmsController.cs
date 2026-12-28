using App.API.Http;
using App.Core.Alarms;
using App.Core.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("alarms")]
[Authorize]
public sealed class AlarmsController(IAlarmService alarmService) : ControllerBase
{
    [HttpGet("rules")]
    [ProducesResponseType(typeof(IReadOnlyList<AlarmRuleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRules(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        CancellationToken cancellationToken = default
    )
    {
        var rules = await alarmService.GetRulesAsync(
            applicationId,
            applicationIds,
            cancellationToken
        );
        return Ok(rules);
    }

    [HttpPost("rules")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AlarmRuleDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateRule(
        [FromBody] CreateAlarmRuleRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await alarmService.CreateRuleAsync(request, cancellationToken);
        return Created($"/api/alarms/rules/{created.Id}", created);
    }

    [HttpPut("rules/{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AlarmRuleDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateRule(
        Guid id,
        [FromBody] UpdateAlarmRuleRequest request,
        CancellationToken cancellationToken
    )
    {
        var updated = await alarmService.UpdateRuleAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpDelete("rules/{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await alarmService.DeleteRuleAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpGet("incidents")]
    [ProducesResponseType(typeof(PagedResultDto<AlarmIncidentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchIncidents(
        [FromQuery] AlarmIncidentQuery query,
        CancellationToken cancellationToken
    )
    {
        var result = await alarmService.SearchIncidentsAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("incidents/{id:guid}")]
    [ProducesResponseType(typeof(AlarmIncidentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetIncidentById(Guid id, CancellationToken cancellationToken)
    {
        var incident = await alarmService.GetIncidentByIdAsync(id, cancellationToken);
        return incident is not null ? Ok(incident) : NotFound();
    }

    [HttpPost("incidents/{id:guid}/acknowledge")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AlarmIncidentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> AcknowledgeIncident(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var updated = await alarmService.AcknowledgeIncidentAsync(id, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("incidents/{id:guid}/resolve")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AlarmIncidentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResolveIncident(Guid id, CancellationToken cancellationToken)
    {
        var updated = await alarmService.ResolveIncidentAsync(id, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("incidents/{id:guid}/exclude-endpoint")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ExcludeIncidentEndpointResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExcludeIncidentEndpoint(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var result = await alarmService.ExcludeIncidentEndpointAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpPost("evaluate")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AlarmEvaluationSummaryDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> EvaluateRules(CancellationToken cancellationToken)
    {
        var result = await alarmService.EvaluateRulesAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("incidents/bulk-acknowledge")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BulkIncidentActionResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> BulkAcknowledgeIncidents(
        [FromBody] BulkIncidentActionRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await alarmService.BulkAcknowledgeIncidentsAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("incidents/bulk-resolve")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BulkIncidentActionResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> BulkResolveIncidents(
        [FromBody] BulkIncidentActionRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await alarmService.BulkResolveIncidentsAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpGet("silences")]
    [ProducesResponseType(typeof(IReadOnlyList<AlarmSilenceWindowDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSilences(
        [FromQuery] bool activeOnly = false,
        CancellationToken cancellationToken = default
    )
    {
        var silences = await alarmService.GetSilenceWindowsAsync(activeOnly, cancellationToken);
        return Ok(silences);
    }

    [HttpPost("silences")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(AlarmSilenceWindowDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateSilence(
        [FromBody] CreateAlarmSilenceWindowRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await alarmService.CreateSilenceWindowAsync(request, cancellationToken);
        return Created($"/api/alarms/silences/{created.Id}", created);
    }

    [HttpDelete("silences/{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .OperatorOrAdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteSilence(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await alarmService.DeleteSilenceWindowAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }
}
