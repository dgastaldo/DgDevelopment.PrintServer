using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PrintServer.Core.Accounts;

namespace PrintServer.Queue.Accounts;

public sealed class SqliteUserStore(IDbContextFactory<QueueDbContext> factory) : IUserStore
{
    private const int SqliteConstraintError = 19;

    public async Task<bool> TryCreateAsync(LocalUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        using var db = factory.CreateDbContext();
        db.Users.Add(ToEntity(user));
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintError })
        {
            return false;
        }
    }

    public async Task<LocalUser?> FindByNameAsync(string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        using var db = factory.CreateDbContext();
        var entity = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Name == name, ct).ConfigureAwait(false);
        return entity is null ? null : ToUser(entity);
    }

    public async Task<IReadOnlyList<LocalUser>> ListAsync(CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var entities = await db.Users.AsNoTracking().OrderBy(u => u.Name).ToListAsync(ct).ConfigureAwait(false);
        return [.. entities.Select(ToUser)];
    }

    public async Task<int> CountAsync(CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        return await db.Users.CountAsync(ct).ConfigureAwait(false);
    }

    public async Task<bool> SetPasswordHashAsync(Guid id, string passwordHash, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        using var db = factory.CreateDbContext();
        var updated = await db.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(u => u.PasswordHash, passwordHash)
                    .SetProperty(u => u.FailedAttempts, 0)
                    .SetProperty(u => u.LockedUntil, (DateTimeOffset?)null),
                ct)
            .ConfigureAwait(false);
        return updated == 1;
    }

    public async Task<bool> SetPermissionsAsync(Guid id, UserPermissions permissions, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var updated = await db.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Permissions, permissions), ct)
            .ConfigureAwait(false);
        return updated == 1;
    }

    public async Task<bool> SetDisabledAsync(Guid id, bool disabled, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var updated = await db.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Disabled, disabled), ct)
            .ConfigureAwait(false);
        return updated == 1;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var deleted = await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        return deleted == 1;
    }

    public async Task RecordFailureAsync(Guid id, int attempts, DateTimeOffset? lockedUntil, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        await db.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(u => u.FailedAttempts, attempts)
                    .SetProperty(u => u.LockedUntil, lockedUntil),
                ct)
            .ConfigureAwait(false);
    }

    public async Task RecordSuccessAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        await db.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(u => u.FailedAttempts, 0)
                    .SetProperty(u => u.LockedUntil, (DateTimeOffset?)null)
                    .SetProperty(u => u.LastLoginAt, now),
                ct)
            .ConfigureAwait(false);
    }

    private static UserEntity ToEntity(LocalUser user) => new()
    {
        Id = user.Id,
        Name = user.Name,
        PasswordHash = user.PasswordHash,
        Permissions = user.Permissions,
        CreatedAt = user.CreatedAt,
        LastLoginAt = user.LastLoginAt,
        FailedAttempts = user.FailedAttempts,
        LockedUntil = user.LockedUntil,
        Disabled = user.Disabled,
    };

    private static LocalUser ToUser(UserEntity entity) => new(
        entity.Id,
        entity.Name,
        entity.PasswordHash,
        entity.Permissions,
        entity.CreatedAt,
        entity.LastLoginAt,
        entity.FailedAttempts,
        entity.LockedUntil,
        entity.Disabled);
}
