using Microsoft.Extensions.Logging;
using PrintServer.Core.Notifications;

namespace PrintServer.Notifications;

public sealed record ChannelResult(string Channel, string? Error)
{
    public bool Succeeded => Error is null;
}

/// <summary>Sends an event through every channel; one that fails does not stop the others.</summary>
public sealed partial class NotificationDispatcher(IEnumerable<INotificationChannel> channels, ILogger<NotificationDispatcher> logger)
{
    private readonly INotificationChannel[] _channels = [.. channels];

    public bool HasChannels => _channels.Length > 0;

    public async Task<IReadOnlyList<ChannelResult>> SendAsync(NotificationEvent notification, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(notification);

        var results = new List<ChannelResult>();
        foreach (var channel in _channels)
        {
            try
            {
                await channel.SendAsync(notification, ct).ConfigureAwait(false);
                results.Add(new ChannelResult(channel.Name, null));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or FormatException or System.Net.Mail.SmtpException or IOException)
            {
                LogFailed(ex, channel.Name, notification.Kind);
                results.Add(new ChannelResult(channel.Name, ex.Message));
            }
        }

        return results;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {Channel} notification '{Kind}' was not delivered.")]
    private partial void LogFailed(Exception exception, string channel, string kind);
}
