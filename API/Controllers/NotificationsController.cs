using App.API.Http;
using App.Core.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("notifications")]
[Authorize]
public sealed class NotificationsController(INotificationChannelService channelService)
    : ControllerBase
{
    [HttpGet("channels")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [ProducesResponseType(typeof(IReadOnlyList<NotificationChannelDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetChannels(CancellationToken cancellationToken)
    {
        var channels = await channelService.GetChannelsAsync(cancellationToken);
        return Ok(channels);
    }

    [HttpPost("channels")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(NotificationChannelDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateChannel(
        [FromBody] CreateNotificationChannelRequest request,
        CancellationToken cancellationToken
    )
    {
        var created = await channelService.CreateChannelAsync(request, cancellationToken);
        return Created($"/api/notifications/channels/{created.Id}", created);
    }

    [HttpPut("channels/{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(NotificationChannelDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateChannel(
        Guid id,
        [FromBody] UpdateNotificationChannelRequest request,
        CancellationToken cancellationToken
    )
    {
        var updated = await channelService.UpdateChannelAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpDelete("channels/{id:guid}")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteChannel(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await channelService.DeleteChannelAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpPost("channels/{id:guid}/test")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(NotificationDispatchResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> TestChannel(Guid id, CancellationToken cancellationToken)
    {
        var result = await channelService.SendTestNotificationAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpPost("digest")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(NotificationDispatchResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SendDigest(
        [FromBody] SendNotificationDigestRequest? request,
        CancellationToken cancellationToken
    )
    {
        var result = await channelService.SendDigestAsync(
            request ?? new SendNotificationDigestRequest(),
            cancellationToken
        );
        return Ok(result);
    }

    [HttpGet("deliveries")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [ProducesResponseType(
        typeof(IReadOnlyList<NotificationDeliveryLogDto>),
        StatusCodes.Status200OK
    )]
    public async Task<IActionResult> GetDeliveryLogs(
        [FromQuery] Guid? channelId,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default
    )
    {
        var logs = await channelService.GetDeliveryLogsAsync(channelId, limit, cancellationToken);
        return Ok(logs);
    }
}
