namespace PrintServer.Core.Notifications;

/// <summary>What was already sent, kept in the database so that a restart does not send everything again.</summary>
public interface INotificationLog
{
    Task<bool> WasSentAsync(string key, CancellationToken ct);

    Task MarkSentAsync(string key, DateTimeOffset now, CancellationToken ct);

    Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken ct);
}
