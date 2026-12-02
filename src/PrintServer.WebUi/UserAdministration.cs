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
    private string NotFound => text["Users.Error.NotFound"];

    public bool LocalAvailable => options.Value.LocalLogin && services.GetService<LocalAccounts>() is not null && services.GetService<IUserStore>() is not null;

    public bool ExternalAvailable => options.Value.IsOidcConfigured && services.GetService<IExternalUserStore>() is not null;

    public bool Available => LocalAvailable || ExternalAvailable;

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
            return UserActionResult.Failure(NotFound);
        }

        var passphrase = await accounts.ResetAsync(user.Name, ct).ConfigureAwait(false);
        return passphrase is null ? UserActionResult.Failure(NotFound) : UserActionResult.Success(user.Name, passphrase);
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
            return UserActionResult.Failure(NotFound);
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
            : UserActionResult.Failure(NotFound);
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
            return UserActionResult.Failure(NotFound);
        }

        if (disabled && !await KeepsAnAdministratorAsync(store, user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.SetDisabledAsync(id, disabled, ct).ConfigureAwait(false)
            ? UserActionResult.Success(user.Name)
            : UserActionResult.Failure(NotFound);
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
            return UserActionResult.Failure(NotFound);
        }

        if (!await KeepsAnAdministratorAsync(store, user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.DeleteAsync(id, ct).ConfigureAwait(false)
            ? UserActionResult.Success(user.Name)
            : UserActionResult.Failure(NotFound);
    }

    private static async Task<LocalUser?> FindAsync(IUserStore store, Guid id, CancellationToken ct) =>
        (await store.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(user => user.Id == id);

    // True when the change leaves an enabled administrator: the user is not one, or another one is left (local or from the identity provider).
    private async Task<bool> KeepsAnAdministratorAsync(IUserStore store, LocalUser user, CancellationToken ct)
    {
        if (user.Disabled || !user.Permissions.HasFlag(UserPermissions.Admin))
        {
            return true;
        }

        return await AnotherAdministratorAsync(store, user.Id, null, ct).ConfigureAwait(false);
    }

    private async Task<bool> AnotherAdministratorAsync(IUserStore localStore, Guid? exceptLocal, Guid? exceptExternal, CancellationToken ct)
    {
        var local = await localStore.ListAsync(ct).ConfigureAwait(false);
        if (local.Any(other => other.Id != exceptLocal && !other.Disabled && other.Permissions.HasFlag(UserPermissions.Admin)))
        {
            return true;
        }

        var externalStore = services.GetService<IExternalUserStore>();
        if (externalStore is null || !options.Value.IsOidcConfigured)
        {
            return false;
        }

        var external = await externalStore.ListAsync(ct).ConfigureAwait(false);
        return external.Any(other => other.Id != exceptExternal && !other.Disabled && other.Effective.HasFlag(UserPermissions.Admin));
    }

    public async Task<IReadOnlyList<ExternalUser>> ListExternalAsync(CancellationToken ct)
    {
        var store = services.GetService<IExternalUserStore>();
        if (store is null || !options.Value.IsOidcConfigured || !await IsAdminAsync().ConfigureAwait(false))
        {
            return [];
        }

        return await store.ListAsync(ct).ConfigureAwait(false);
    }

    public async Task<UserActionResult> SetExternalPermissionsAsync(Guid id, UserPermissions extra, CancellationToken ct)
    {
        var (store, error) = await PrepareExternalAsync().ConfigureAwait(false);
        if (store is null)
        {
            return error!;
        }

        var user = (await store.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(other => other.Id == id);
        if (user is null)
        {
            return UserActionResult.Failure(NotFound);
        }

        var lostAdmin = !user.Disabled && user.Effective.HasFlag(UserPermissions.Admin) && !(user.TokenPermissions | extra).HasFlag(UserPermissions.Admin);
        if (lostAdmin && !await HasAnotherAdministratorAsync(user.Id, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.SetExtraPermissionsAsync(id, extra, ct).ConfigureAwait(false) ? UserActionResult.Success(user.Name) : UserActionResult.Failure(NotFound);
    }

    public async Task<UserActionResult> SetExternalDisabledAsync(Guid id, bool disabled, CancellationToken ct)
    {
        var (store, error) = await PrepareExternalAsync().ConfigureAwait(false);
        if (store is null)
        {
            return error!;
        }

        var user = (await store.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(other => other.Id == id);
        if (user is null)
        {
            return UserActionResult.Failure(NotFound);
        }

        if (disabled && !await KeepsExternalAdministratorAsync(user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.SetDisabledAsync(id, disabled, ct).ConfigureAwait(false) ? UserActionResult.Success(user.Name) : UserActionResult.Failure(NotFound);
    }

    public async Task<UserActionResult> ForgetExternalAsync(Guid id, CancellationToken ct)
    {
        var (store, error) = await PrepareExternalAsync().ConfigureAwait(false);
        if (store is null)
        {
            return error!;
        }

        var user = (await store.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(other => other.Id == id);
        if (user is null)
        {
            return UserActionResult.Failure(NotFound);
        }

        if (!await KeepsExternalAdministratorAsync(user, ct).ConfigureAwait(false))
        {
            return UserActionResult.Failure(text["Users.Error.LastAdmin"]);
        }

        return await store.DeleteAsync(id, ct).ConfigureAwait(false) ? UserActionResult.Success(user.Name) : UserActionResult.Failure(NotFound);
    }

    private async Task<bool> KeepsExternalAdministratorAsync(ExternalUser user, CancellationToken ct) =>
        user.Disabled || !user.Effective.HasFlag(UserPermissions.Admin) || await HasAnotherAdministratorAsync(user.Id, ct).ConfigureAwait(false);

    private async Task<bool> HasAnotherAdministratorAsync(Guid exceptExternal, CancellationToken ct)
    {
        var localStore = services.GetService<IUserStore>();
        if (localStore is not null && options.Value.LocalLogin)
        {
            return await AnotherAdministratorAsync(localStore, null, exceptExternal, ct).ConfigureAwait(false);
        }

        var externalStore = services.GetService<IExternalUserStore>();
        return externalStore is not null
            && (await externalStore.ListAsync(ct).ConfigureAwait(false)).Any(other => other.Id != exceptExternal && !other.Disabled && other.Effective.HasFlag(UserPermissions.Admin));
    }

    private async Task<(IExternalUserStore? Store, UserActionResult? Error)> PrepareExternalAsync()
    {
        if (!await IsAdminAsync().ConfigureAwait(false))
        {
            return (null, UserActionResult.Failure(text["Error.Denied"]));
        }

        var store = services.GetService<IExternalUserStore>();
        return store is null || !options.Value.IsOidcConfigured ? (null, UserActionResult.Failure(text["Users.Unavailable"])) : (store, null);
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
