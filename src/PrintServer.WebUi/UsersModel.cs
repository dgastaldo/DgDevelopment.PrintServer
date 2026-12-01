using System.Globalization;
using PrintServer.Core.Accounts;

namespace PrintServer.WebUi;

internal enum UserState
{
    Active,
    Disabled,
    Locked,
}

/// <summary>What the Users page shows and does, apart from the markup: the list, the form to create a user, the message and the passphrase just given.</summary>
public sealed class UsersModel(UserAdministration administration, UiText text)
{
    public static readonly (UserPermissions Flag, string Key)[] Flags =
    [
        (UserPermissions.View, "Users.Perm.View"),
        (UserPermissions.Manage, "Users.Perm.Manage"),
        (UserPermissions.Add, "Users.Perm.Add"),
        (UserPermissions.Admin, "Users.Perm.Admin"),
    ];

    public IReadOnlyList<LocalUser> Users { get; private set; } = [];

    public string Name { get; set; } = string.Empty;

    public UserPermissions NewPermissions { get; private set; } = UserPermissions.View | UserPermissions.Manage | UserPermissions.Add;

    public string? Error { get; private set; }

    public UserActionResult? Secret { get; private set; }

    public bool SecretIsNew { get; private set; }

    public Guid? ConfirmDelete { get; set; }

    public bool Available => administration.Available;

    public async Task LoadAsync(CancellationToken ct) => Users = await administration.ListAsync(ct).ConfigureAwait(false);

    public void ToggleNew(UserPermissions flag, bool on) => NewPermissions = on ? NewPermissions | flag : NewPermissions & ~flag;

    public async Task CreateAsync(CancellationToken ct)
    {
        var result = await administration.CreateAsync(Name, NewPermissions, ct).ConfigureAwait(false);
        if (result.Succeeded)
        {
            Name = string.Empty;
        }

        await ShowAsync(result, isNew: true, keepSecret: false, ct).ConfigureAwait(false);
    }

    public async Task ResetAsync(LocalUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        await ShowAsync(await administration.ResetAsync(user.Id, ct).ConfigureAwait(false), isNew: false, keepSecret: false, ct).ConfigureAwait(false);
    }

    public async Task TogglePermissionAsync(LocalUser user, UserPermissions flag, bool on, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        var permissions = on ? user.Permissions | flag : user.Permissions & ~flag;
        await ShowAsync(await administration.SetPermissionsAsync(user.Id, permissions, ct).ConfigureAwait(false), isNew: false, keepSecret: true, ct).ConfigureAwait(false);
    }

    public async Task ToggleDisabledAsync(LocalUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        await ShowAsync(await administration.SetDisabledAsync(user.Id, !user.Disabled, ct).ConfigureAwait(false), isNew: false, keepSecret: true, ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(LocalUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        ConfirmDelete = null;
        await ShowAsync(await administration.DeleteAsync(user.Id, ct).ConfigureAwait(false), isNew: false, keepSecret: true, ct).ConfigureAwait(false);
    }

    public string StateLabel(LocalUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return text[StateKey(user)];
    }

    public static string StateClass(LocalUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return StateOf(user) switch
        {
            UserState.Disabled => "muted",
            UserState.Locked => "bad",
            _ => "ok",
        };
    }

    public string LastLogin(LocalUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.LastLoginAt is { } at ? at.ToLocalTime().ToString("g", CultureInfo.GetCultureInfo(text.Language)) : text["Users.Never"];
    }

    private static UserState StateOf(LocalUser user)
    {
        if (user.Disabled)
        {
            return UserState.Disabled;
        }

        return user.LockedUntil > DateTimeOffset.UtcNow ? UserState.Locked : UserState.Active;
    }

    private static string StateKey(LocalUser user) => StateOf(user) switch
    {
        UserState.Disabled => "Users.Disabled",
        UserState.Locked => "Users.Locked",
        _ => "Users.Active",
    };

    private async Task ShowAsync(UserActionResult result, bool isNew, bool keepSecret, CancellationToken ct)
    {
        Error = result.Succeeded ? null : result.Error;
        if (result.Passphrase is not null)
        {
            Secret = result;
            SecretIsNew = isNew;
        }
        else if (!keepSecret)
        {
            Secret = null;
        }

        await LoadAsync(ct).ConfigureAwait(false);
    }
}
