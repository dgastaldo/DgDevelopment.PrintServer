namespace PrintServer.Queue;

public sealed class SentNotificationEntity
{
    public string Key { get; set; } = string.Empty;

    public DateTimeOffset SentAt { get; set; }
}
