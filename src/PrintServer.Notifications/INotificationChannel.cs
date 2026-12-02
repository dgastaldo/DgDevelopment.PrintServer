using PrintServer.Core.Notifications;

namespace PrintServer.Notifications;

public interface INotificationChannel
{
    string Name { get; }

    /// <summary>Sends the event; throws when it could not be delivered.</summary>
    Task SendAsync(NotificationEvent notification, CancellationToken ct);
}
