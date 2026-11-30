namespace PrintServer.Core.Accounts;

public interface IUserStore
{
    Task<bool> TryCreateAsync(LocalUser user, CancellationToken ct);

    Task<LocalUser?> FindByNameAsync(string name, CancellationToken ct);

    Task<IReadOnlyList<LocalUser>> ListAsync(CancellationToken ct);

    Task<int> CountAsync(CancellationToken ct);

    Task<bool> SetPasswordHashAsync(Guid id, string passwordHash, CancellationToken ct);

    Task<bool> SetPermissionsAsync(Guid id, UserPermissions permissions, CancellationToken ct);

    Task<bool> SetDisabledAsync(Guid id, bool disabled, CancellationToken ct);

    Task<bool> DeleteAsync(Guid id, CancellationToken ct);

    Task RecordFailureAsync(Guid id, int attempts, DateTimeOffset? lockedUntil, CancellationToken ct);

    Task RecordSuccessAsync(Guid id, DateTimeOffset now, CancellationToken ct);
}
