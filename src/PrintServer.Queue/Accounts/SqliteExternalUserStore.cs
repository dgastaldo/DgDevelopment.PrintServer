using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PrintServer.Core.Accounts;

namespace PrintServer.Queue.Accounts;

public sealed class SqliteExternalUserStore(IDbContextFactory<QueueDbContext> factory) : IExternalUserStore
{
    private const int SqliteConstraintError = 19;

    public async Task<ExternalUser> RecordSignInAsync(string issuer, string subject, string name, UserPermissions tokenPermissions, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var db = factory.CreateDbContext();
            var entity = await db.ExternalUsers.FirstOrDefaultAsync(user => user.Issuer == issuer && user.Subject == subject, ct).ConfigureAwait(false);
            if (entity is null)
            {
                entity = new ExternalUserEntity { Id = Guid.NewGuid(), Issuer = issuer, Subject = subject, FirstSeenAt = now };
                db.ExternalUsers.Add(entity);
            }

            entity.Name = name;
            entity.TokenPermissions = tokenPermissions;
            entity.LastSeenAt = now;
            try
            {
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                return ToUser(entity);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintError })
            {
                // Two first sign-ins of the same user at once: the second one finds the row of the first.
            }
        }

        throw new InvalidOperationException("The user could not be recorded.");
    }

    public async Task<IReadOnlyList<ExternalUser>> ListAsync(CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var entities = await db.ExternalUsers.AsNoTracking().OrderBy(user => user.Name).ThenBy(user => user.Issuer).ToListAsync(ct).ConfigureAwait(false);
        return [.. entities.Select(ToUser)];
    }

    public async Task<bool> SetExtraPermissionsAsync(Guid id, UserPermissions permissions, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var updated = await db.ExternalUsers
            .Where(user => user.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.ExtraPermissions, permissions), ct)
            .ConfigureAwait(false);
        return updated == 1;
    }

    public async Task<bool> SetDisabledAsync(Guid id, bool disabled, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        var updated = await db.ExternalUsers
            .Where(user => user.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Disabled, disabled), ct)
            .ConfigureAwait(false);
        return updated == 1;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        using var db = factory.CreateDbContext();
        return await db.ExternalUsers.Where(user => user.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) == 1;
    }

    private static ExternalUser ToUser(ExternalUserEntity entity) => new(
        entity.Id,
        entity.Issuer,
        entity.Subject,
        entity.Name,
        entity.TokenPermissions,
        entity.ExtraPermissions,
        entity.Disabled,
        entity.FirstSeenAt,
        entity.LastSeenAt);
}
