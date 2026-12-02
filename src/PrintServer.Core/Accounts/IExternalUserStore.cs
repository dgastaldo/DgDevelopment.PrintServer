namespace PrintServer.Core.Accounts;

public interface IExternalUserStore
{
    /// <summary>Creates the user the first time it signs in, then keeps its name and the permissions of the token up to date.</summary>
    Task<ExternalUser> RecordSignInAsync(string issuer, string subject, string name, UserPermissions tokenPermissions, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ExternalUser>> ListAsync(CancellationToken ct);

    Task<bool> SetExtraPermissionsAsync(Guid id, UserPermissions permissions, CancellationToken ct);

    Task<bool> SetDisabledAsync(Guid id, bool disabled, CancellationToken ct);

    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}
