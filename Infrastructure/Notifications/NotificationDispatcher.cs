using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using App.Core.Notifications;
using App.Core.Observability;

namespace App.Infrastructure.Notifications;

public sealed class NotificationDispatcher(HttpClient httpClient) : INotificationDispatcher
{
    private static readonly HttpRequestOptionsKey<bool> LenserInternalRequestOption = new(
        "Lenser.SdkInternalRequest"
    );

    public async Task<NotificationTransportOutcome> DispatchAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.Subject))
        {
            return new NotificationTransportOutcome(false, "Notification subject cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(command.MessageBody))
        {
            return new NotificationTransportOutcome(
                false,
                "Notification message body cannot be empty."
            );
        }

        using var _ = LenserSuppressionScope.Begin();

        try
        {
            return command.ChannelType switch
            {
                NotificationChannelType.Ntfy => await DispatchNtfyAsync(command, cancellationToken),
                NotificationChannelType.SlackWebhook => await DispatchSlackAsync(
                    command,
                    cancellationToken
                ),
                NotificationChannelType.DiscordWebhook => await DispatchDiscordAsync(
                    command,
                    cancellationToken
                ),
                NotificationChannelType.Pushover => await DispatchPushoverAsync(
                    command,
                    cancellationToken
                ),
                NotificationChannelType.SmtpEmail => await DispatchSmtpAsync(
                    command,
                    cancellationToken
                ),
                _ => new NotificationTransportOutcome(
                    false,
                    $"Unsupported channel type: {command.ChannelType}"
                ),
            };
        }
        catch (Exception ex)
        {
            return new NotificationTransportOutcome(false, $"Delivery failed: {ex.Message}");
        }
    }

    private async Task<NotificationTransportOutcome> DispatchNtfyAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken
    )
    {
        if (
            string.IsNullOrWhiteSpace(command.EndpointUrl)
            || !Uri.TryCreate(command.EndpointUrl, UriKind.Absolute, out var uri)
        )
        {
            return new NotificationTransportOutcome(false, "Invalid or missing ntfy endpoint URL.");
        }

        if (IsSimulatedEndpoint(uri))
        {
            return new NotificationTransportOutcome(true, $"Simulated 200 OK (Ntfy -> {uri.Host})");
        }

        if (await ValidateWebhookTargetAsync(uri, cancellationToken) is { } ssrfError)
        {
            return new NotificationTransportOutcome(false, ssrfError);
        }

        var priority = command.Severity switch
        {
            AlarmSeverity.Critical => "urgent",
            AlarmSeverity.Warning => "high",
            _ => "default",
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(command.MessageBody, Encoding.UTF8, "text/plain"),
        };
        request.Options.Set(LenserInternalRequestOption, true);
        request.Headers.TryAddWithoutValidation("Title", command.Subject);
        request.Headers.TryAddWithoutValidation("Priority", priority);
        request.Headers.TryAddWithoutValidation("Tags", "rotating_light,lenser");

        if (!string.IsNullOrWhiteSpace(command.AccessTokenOrKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                command.AccessTokenOrKey.Trim()
            );
        }

        using var response = await httpClient.SendAsync(request, cancellationToken);
        return new NotificationTransportOutcome(
            response.IsSuccessStatusCode,
            $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
        );
    }

    private async Task<NotificationTransportOutcome> DispatchSlackAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken
    )
    {
        if (
            string.IsNullOrWhiteSpace(command.EndpointUrl)
            || !Uri.TryCreate(command.EndpointUrl, UriKind.Absolute, out var uri)
        )
        {
            return new NotificationTransportOutcome(false, "Invalid or missing Slack webhook URL.");
        }

        if (IsSimulatedEndpoint(uri))
        {
            return new NotificationTransportOutcome(
                true,
                $"Simulated 200 OK (SlackWebhook -> {uri.Host})"
            );
        }

        if (await ValidateWebhookTargetAsync(uri, cancellationToken) is { } ssrfError)
        {
            return new NotificationTransportOutcome(false, ssrfError);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(
                new { text = $"*{command.Subject}*\n{command.MessageBody}" }
            ),
        };
        request.Options.Set(LenserInternalRequestOption, true);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        return new NotificationTransportOutcome(
            response.IsSuccessStatusCode,
            $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
        );
    }

    private async Task<NotificationTransportOutcome> DispatchDiscordAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken
    )
    {
        if (
            string.IsNullOrWhiteSpace(command.EndpointUrl)
            || !Uri.TryCreate(command.EndpointUrl, UriKind.Absolute, out var uri)
        )
        {
            return new NotificationTransportOutcome(
                false,
                "Invalid or missing Discord webhook URL."
            );
        }

        if (IsSimulatedEndpoint(uri))
        {
            return new NotificationTransportOutcome(
                true,
                $"Simulated 200 OK (DiscordWebhook -> {uri.Host})"
            );
        }

        if (await ValidateWebhookTargetAsync(uri, cancellationToken) is { } ssrfError)
        {
            return new NotificationTransportOutcome(false, ssrfError);
        }

        var color = command.Severity switch
        {
            AlarmSeverity.Critical => 0xED4245,
            AlarmSeverity.Warning => 0xF59E0B,
            _ => 0x5865F2,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(
                new
                {
                    username = "Lenser",
                    embeds = new[]
                    {
                        new
                        {
                            title = Truncate(command.Subject, 256),
                            description = Truncate(command.MessageBody, 4096),
                            color,
                            footer = new { text = $"Lenser · {command.ChannelName}" },
                            timestamp = DateTimeOffset.UtcNow.ToString("O"),
                        },
                    },
                }
            ),
        };
        request.Options.Set(LenserInternalRequestOption, true);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        return new NotificationTransportOutcome(
            response.IsSuccessStatusCode,
            $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
        );
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength
            ? value
            : string.Concat(value.AsSpan(0, maxLength - 3), "...");
    }

    private async Task<NotificationTransportOutcome> DispatchPushoverAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken
    )
    {
        if (
            string.IsNullOrWhiteSpace(command.AccessTokenOrKey)
            || string.IsNullOrWhiteSpace(command.RecipientOrUserKey)
        )
        {
            return new NotificationTransportOutcome(
                false,
                "Pushover requires both an Application API Token and a User/Group Key."
            );
        }

        var endpointUrl = string.IsNullOrWhiteSpace(command.EndpointUrl)
            ? "https://api.pushover.net/1/messages.json"
            : command.EndpointUrl.Trim();

        if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri))
        {
            return new NotificationTransportOutcome(false, "Invalid Pushover endpoint URL.");
        }

        if (IsSimulatedEndpoint(uri))
        {
            return new NotificationTransportOutcome(
                true,
                $"Simulated 200 OK (Pushover -> {uri.Host})"
            );
        }

        if (await ValidateWebhookTargetAsync(uri, cancellationToken) is { } ssrfError)
        {
            return new NotificationTransportOutcome(false, ssrfError);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(
                new
                {
                    token = command.AccessTokenOrKey.Trim(),
                    user = command.RecipientOrUserKey.Trim(),
                    title = command.Subject,
                    message = command.MessageBody,
                    priority = command.Severity == AlarmSeverity.Critical ? 1 : 0,
                }
            ),
        };
        request.Options.Set(LenserInternalRequestOption, true);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        return new NotificationTransportOutcome(
            response.IsSuccessStatusCode,
            $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
        );
    }

    private Task<NotificationTransportOutcome> DispatchSmtpAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (
            string.IsNullOrWhiteSpace(command.SmtpHost)
            || string.IsNullOrWhiteSpace(command.RecipientOrUserKey)
        )
        {
            return Task.FromResult(
                new NotificationTransportOutcome(
                    false,
                    "SMTP Email requires both an SMTP Host and a Recipient Email Address."
                )
            );
        }

        var host = command.SmtpHost.Trim();
        var recipient = command.RecipientOrUserKey.Trim();
        var port = command.SmtpPort is > 0 and <= 65535 ? command.SmtpPort.Value : 587;

        if (IsSimulatedSmtpHost(host))
        {
            return Task.FromResult(
                new NotificationTransportOutcome(
                    true,
                    $"Simulated SMTP 250 OK ({host}:{port} -> {recipient})"
                )
            );
        }

        var fromAddress = string.IsNullOrWhiteSpace(command.SmtpFromAddress)
            ? "lenser@localhost"
            : command.SmtpFromAddress.Trim();

        using var message = new MailMessage(
            fromAddress,
            recipient,
            command.Subject,
            command.MessageBody
        );
        using var client = new SmtpClient(host, port) { EnableSsl = command.SmtpUseSsl };

        if (
            !string.IsNullOrWhiteSpace(command.SmtpUsername)
            && !string.IsNullOrWhiteSpace(command.AccessTokenOrKey)
        )
        {
            client.Credentials = new NetworkCredential(
                command.SmtpUsername.Trim(),
                command.AccessTokenOrKey.Trim()
            );
        }

        client.Send(message);
        return Task.FromResult(
            new NotificationTransportOutcome(true, $"SMTP 250 OK ({host}:{port} -> {recipient})")
        );
    }

    internal static bool IsSimulatedEndpoint(Uri uri)
    {
        if (string.Equals(uri.Scheme, "mock", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var host = uri.Host;
        return string.Equals(host, "mock.local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".mock.local", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "example.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".example.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "example", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".example", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "invalid", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSimulatedSmtpHost(string host)
    {
        return host.StartsWith("mock", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("example.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".example", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> ValidateWebhookTargetAsync(
        Uri uri,
        CancellationToken cancellationToken
    )
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return "Webhook URLs must use http:// or https://.";
        }

        var host = uri.DnsSafeHost.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (
            string.IsNullOrWhiteSpace(host)
            || host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
        )
        {
            return "Local or internal webhook hosts are not permitted.";
        }

        if (IPAddress.TryParse(host, out var literalIp))
        {
            return IsPrivateOrReservedIp(literalIp)
                ? "Private, loopback, or link-local IP webhook URLs are not permitted."
                : null;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            if (addresses.Any(IsPrivateOrReservedIp))
            {
                return $"Webhook host '{uri.DnsSafeHost}' resolves to a restricted IP address.";
            }
        }
        catch (SocketException)
        {
            // Let HTTP client handle transient DNS/test-mock errors.
        }

        return null;
    }

    private static bool IsPrivateOrReservedIp(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 when bytes[1] >= 64 && bytes[1] <= 127 => true,
                127 => true,
                169 when bytes[1] == 254 => true,
                172 when bytes[1] >= 16 && bytes[1] <= 31 => true,
                192 when bytes[1] == 168 => true,
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (
                address.Equals(IPAddress.IPv6Any)
                || address.Equals(IPAddress.IPv6Loopback)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast
            )
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            if ((bytes[0] & 0xfe) == 0xfc)
            {
                return true;
            }
        }

        return false;
    }
}
