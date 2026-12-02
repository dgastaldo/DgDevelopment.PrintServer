using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PrintServer.Core.Notifications;

namespace PrintServer.Queue;

public sealed class SqliteNotificationLog(IDbContextFactory<QueueDbContext> factory) : INotificationLog
{
    private const int SqliteConstraintError = 19;

    public async Task<bool> WasSentAsync(string key, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        using var db = factory.CreateDbContext();
        return await db.SentNotifications.AnyAsync(sent => sent.Key == key, ct).ConfigureAwait(false);
    }

    public async Task MarkSentAsync(string key, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        using var db = factory.CreateDbContext();
        db.SentNotifications.Add(new SentNotificationEntity { Key = key, SentAt = now });
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintError })
        {
            // Already marked: nothing to do.
        }
    }

    public async Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        return await db.SentNotifications.Where(sent => sent.SentAt < olderThan).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }
}
