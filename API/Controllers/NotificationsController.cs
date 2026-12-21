using System.Security.Claims;
using App.API.Http;
using App.Core.Exceptions;
using App.Core.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("notifications")]
[Authorize]
public sealed class NotificationsController(
    INotificationChannelService channelService,
    INotificationService notificationService
) : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    [HttpGet]
    [ProducesResponseType(typeof(NotificationFeedDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetFeed(
        [FromQuery] bool unreadOnly = false,
        [FromQuery] int limit = 40,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return Ok(
            await notificationService.GetFeedAsync(
                userId.Value,
                unreadOnly,
                limit,
                cancellationToken
            )
        );
    }

    [HttpGet("unread-count")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetUnreadCount(CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var unreadCount = await notificationService.GetUnreadCountAsync(
            userId.Value,
            cancellationToken
        );
        return Ok(new { unreadCount });
    }

    [HttpPost("{notificationId:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkRead(
        Guid notificationId,
        CancellationToken cancellationToken
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        try
        {
            await notificationService.MarkReadAsync(
                userId.Value,
                notificationId,
                cancellationToken
            );
            return NoContent();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Notification not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        await notificationService.MarkAllReadAsync(userId.Value, cancellationToken);
        return NoContent();
    }

    [HttpGet("preferences")]
    [ProducesResponseType(typeof(UserNotificationPreferenceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetPreferences(CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return Ok(await notificationService.GetPreferencesAsync(userId.Value, cancellationToken));
    }

    [HttpPut("preferences")]
    [ProducesResponseType(typeof(UserNotificationPreferenceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UpdatePreferences(
        [FromBody] UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        try
        {
            return Ok(
                await notificationService.UpdatePreferencesAsync(
                    userId.Value,
                    request,
                    cancellationToken
                )
            );
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("timezone")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SyncTimeZone(
        [FromBody] SyncTimeZoneRequest request,
        CancellationToken cancellationToken
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        await notificationService.SyncTimeZoneIfUnsetAsync(
            userId.Value,
            request.TimeZoneId,
            cancellationToken
        );
        return NoContent();
    }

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
