using PrintServer.Core.Notifications;

namespace PrintServer.Notifications;

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>The events to send (see <see cref="NotificationKinds"/>); when empty, the ones that are on by default.</summary>
    public IList<string> Events { get; } = [];

    /// <summary>The language of the messages: <c>en</c> or <c>it</c>.</summary>
    public string Language { get; set; } = "en";

    public int AwaitingFlipAfterMinutes { get; set; } = 15;

    public int PrinterProblemAfterMinutes { get; set; } = 5;

    /// <summary>What happened longer ago than this is not told (so that turning notifications on does not send the whole history).</summary>
    public int RecentMinutes { get; set; } = 60;

    public int CheckEverySeconds { get; set; } = 30;

    public WebhookOptions Webhook { get; } = new();

    public EmailOptions Email { get; } = new();

    public bool HasChannel => Webhook.IsConfigured || Email.IsConfigured;

    public bool IsEnabled(string kind) =>
        (Events.Count == 0 ? NotificationKinds.Defaults : (IEnumerable<string>)Events).Contains(kind, StringComparer.OrdinalIgnoreCase);
}

public sealed class WebhookOptions
{
    public static readonly string[] Formats = ["json", "text", "slack", "discord"];

    public Uri? Url { get; set; }

    /// <summary><c>json</c> (the default), <c>text</c> (ntfy and similar: the message as the body, the title in a header), <c>slack</c> (Slack, Mattermost, Rocket.Chat) or <c>discord</c>.</summary>
    public string Format { get; set; } = "json";

    /// <summary>When set, the body is signed with HMAC-SHA256 and the signature is sent in <c>X-PrintServer-Signature</c>.</summary>
    public string? Secret { get; set; }

    public Dictionary<string, string> Headers { get; } = [];

    public bool IsConfigured =>
        Url is { IsAbsoluteUri: true, Scheme: "http" or "https" } && Formats.Contains(Format, StringComparer.OrdinalIgnoreCase);
}

public sealed class EmailOptions
{
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    /// <summary>STARTTLS on the port (587). Implicit TLS (465) is not supported.</summary>
    public bool UseStartTls { get; set; } = true;

    public string? User { get; set; }

    public string? Password { get; set; }

    public string? From { get; set; }

    public IList<string> To { get; } = [];

    public string SubjectPrefix { get; set; } = "[PrintServer]";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From) && To.Count > 0;
}
