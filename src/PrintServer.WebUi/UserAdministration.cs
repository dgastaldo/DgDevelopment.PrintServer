using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Queue.Accounts;
using PrintServer.WebUi.Authentication;

namespace PrintServer.WebUi;

public sealed record UserActionResult(bool Succeeded, string? Error, string? Name, string? Passphrase)
{
    public static UserActionResult Failure(string error) => new(false, error, null, null);

    public static UserActionResult Success(string? name = null, string? passphrase = null) => new(true, null, name, passphrase);
}

/// <summary>
/// What the administrator does with the local users from the web page. Every call checks the permission again, and none can
/// leave the page without an enabled administrator.
/// </summary>
public sealed class UserAdministration(
    AuthenticationStateProvider authentication,
    IAuthorizationService authorization,
    IServiceProvider services,
    IOptions<WebUiOptions> options,
    UiText text)
{
    public bool Available => options.Value.LocalLogin && services.GetService<LocalAccounts>() is not null && services.GetService<IUserStore>() is not null;

    public async Task<IReadOnlyList<LocalUser>> ListAsync(CancellationToken ct)
    {
        var store = services.GetService<IUserStore>();
        if (store is null || !await IsAdminAsync().ConfigureAwait(false))
        {
            return [];
        }

        return await store.ListAsync(ct).ConfigureAwait(false);
    }

    public async Task<UserActionResult> CreateAsync(string? name, UserPermissions permissions, CancellationToken ct)
    {
        var (accounts, _, error) = await PrepareAsync().ConfigureAwait(false);
        if (accounts is null)
        {
            return error!;
        }

        var trimmed = name?.Trim();
        if (!LocalAccounts.IsValidName(trimmed) || permissions == UserPermissions.None)
        {
            return UserActionResult.Failure(text["Users.Error.Invalid"]);
        }

        var created = await accounts.CreateAsync(trimmed!, permissions, ct).ConfigureAwait(false);
        return created is null ? UserActionResult.Failure(text["Users.Error.Exists"]) : UserActionResult.Success(created.User.Name, created.Passphrase);
    }

    public async Task<UserActionResult> ResetAsync(Guid id, CancellationToken ct)
    {
        var (accounts, store, error) = await PrepareAsync().ConfigureAwait(false);
        if (accounts is null || store is null)
        {
            return error!;
        }

        var user = await FindAsync(store, id, ct).ConfigureAwait(false);
        if (user is null)
        {
            return UserActionResult.Failure(text["Users.Error.NotFound"]);
        }

        var passphrase = await accounts.ResetAsync(user.Name, ct).ConfigureAwait(false);
        return passphrase is null ? UserActionResult.Failure(text["Users.Error.NotFound"]) : UserActionResult.Success(user.Name, passphrase);
    }

    public async Task<UserActionResult> SetPermissionsAsync(Guid id, UserPermissions permissions, CancellationToken ct)
    {
        var (_, store, error) = await PrepareAsync().ConfigureAwait(false);
        if (store is null)
        {
            return error!;
        }

        var user = await FindAsync(store, id, ct).ConfigureAwait(false);
        if (user is null)
        {
            return UserActionResult.Failure(text["Users.Error.NotFound"]);
        }

        if (permissions == UserPermissions.None)
        {
            return UserActionResult.Failure(text["Users.Error.Invalid"]);
        }

        if (!permissions.HasFlag(UserPermissions.Admin) && !await KeepsAnAdministratorAsync(store, user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.SetPermissionsAsync(id, permissions, ct).ConfigureAwait(false)
            ? UserActionResult.Success(user.Name)
            : UserActionResult.Failure(text["Users.Error.NotFound"]);
    }

    public async Task<UserActionResult> SetDisabledAsync(Guid id, bool disabled, CancellationToken ct)
    {
        var (_, store, error) = await PrepareAsync().ConfigureAwait(false);
        if (store is null)
        {
            return error!;
        }

        var user = await FindAsync(store, id, ct).ConfigureAwait(false);
        if (user is null)
        {
            return UserActionResult.Failure(text["Users.Error.NotFound"]);
        }

        if (disabled && !await KeepsAnAdministratorAsync(store, user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.SetDisabledAsync(id, disabled, ct).ConfigureAwait(false)
            ? UserActionResult.Success(user.Name)
            : UserActionResult.Failure(text["Users.Error.NotFound"]);
    }

    public async Task<UserActionResult> DeleteAsync(Guid id, CancellationToken ct)
    {
        var (_, store, error) = await PrepareAsync().ConfigureAwait(false);
        if (store is null)
        {
            return error!;
        }

        var user = await FindAsync(store, id, ct).ConfigureAwait(false);
        if (user is null)
        {
            return UserActionResult.Failure(text["Users.Error.NotFound"]);
        }

        if (!await KeepsAnAdministratorAsync(store, user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.DeleteAsync(id, ct).ConfigureAwait(false)
            ? UserActionResult.Success(user.Name)
            : UserActionResult.Failure(text["Users.Error.NotFound"]);
    }

    private static async Task<LocalUser?> FindAsync(IUserStore store, Guid id, CancellationToken ct) =>
        (await store.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(user => user.Id == id);

    // True when the change leaves an enabled administrator: the user is not one, or another one is left.
    private static async Task<bool> KeepsAnAdministratorAsync(IUserStore store, LocalUser user, CancellationToken ct)
    {
        if (user.Disabled || !user.Permissions.HasFlag(UserPermissions.Admin))
        {
            return true;
        }

        var users = await store.ListAsync(ct).ConfigureAwait(false);
        return users.Any(other => other.Id != user.Id && !other.Disabled && other.Permissions.HasFlag(UserPermissions.Admin));
    }

    private async Task<(LocalAccounts? Accounts, IUserStore? Store, UserActionResult? Error)> PrepareAsync()
    {
        if (!await IsAdminAsync().ConfigureAwait(false))
        {
            return (null, null, UserActionResult.Failure(text["Error.Denied"]));
        }

        var accounts = services.GetService<LocalAccounts>();
        var store = services.GetService<IUserStore>();
        return !options.Value.LocalLogin || accounts is null || store is null
            ? (null, null, UserActionResult.Failure(text["Users.Unavailable"]))
            : (accounts, store, null);
    }

    private async Task<bool> IsAdminAsync()
    {
        var state = await authentication.GetAuthenticationStateAsync().ConfigureAwait(false);
        return (await authorization.AuthorizeAsync(state.User, WebUiPermissions.AdminPolicy).ConfigureAwait(false)).Succeeded;
    }
}
