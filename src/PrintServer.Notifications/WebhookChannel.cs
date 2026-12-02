using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using PrintServer.Core.Notifications;

namespace PrintServer.Notifications;

/// <summary>Posts the event to an address: JSON, plain text (ntfy), or the formats of Slack-like and Discord webhooks.</summary>
public sealed class WebhookChannel(HttpClient http, NotificationOptions options) : INotificationChannel
{
    public const string SignatureHeader = "X-PrintServer-Signature";

    public string Name => "webhook";

    public async Task SendAsync(NotificationEvent notification, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(notification);

        var settings = options.Webhook;
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.Url);
        var body = Body(settings.Format, notification, out var contentType);
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType) { CharSet = "utf-8" };
        if (string.Equals(settings.Format, "text", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.TryAddWithoutValidation("Title", Ascii(notification.Title));
        }

        foreach (var (name, value) in settings.Headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        if (!string.IsNullOrEmpty(settings.Secret))
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(settings.Secret));
            request.Headers.TryAddWithoutValidation(SignatureHeader, "sha256=" + Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))));
        }

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"The webhook answered {(int)response.StatusCode} {response.ReasonPhrase}.", null, response.StatusCode);
        }
    }

    internal static string Body(string format, NotificationEvent notification, out string contentType)
    {
        contentType = "application/json";
        switch (format.ToUpperInvariant())
        {
            case "TEXT":
                contentType = "text/plain";
                return notification.Message;
            case "SLACK":
                return System.Text.Json.JsonSerializer.Serialize(new { text = $"*{notification.Title}*\n{notification.Message}" });
            case "DISCORD":
                return System.Text.Json.JsonSerializer.Serialize(new { content = $"**{notification.Title}**\n{notification.Message}" });
            default:
                return System.Text.Json.JsonSerializer.Serialize(new
                {
                    kind = notification.Kind,
                    key = notification.Key,
                    title = notification.Title,
                    message = notification.Message,
                    at = notification.At.ToString("o", CultureInfo.InvariantCulture),
                    host = Environment.MachineName,
                });
        }
    }

    // HTTP header values are ASCII: the title also travels in the body, so here it only loses the accents.
    private static string Ascii(string text) =>
        new([.. text.Normalize(NormalizationForm.FormD).Where(character => character is >= ' ' and <= '~')]);
}
