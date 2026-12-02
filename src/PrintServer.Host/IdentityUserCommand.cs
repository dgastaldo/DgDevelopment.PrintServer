using System.Globalization;
using PrintServer.Core.Accounts;

namespace PrintServer.Host;

/// <summary>The users that signed in through the identity provider: seen, blocked and given permissions here (the accounts stay in the provider).</summary>
internal static class IdentityUserCommand
{
    public const string Usage = """
          identity list
          identity block <name|id>
          identity unblock <name|id>
          identity permissions <name|id> <view,manage,add,admin|none>   permissions added here to those of the token
          identity forget <name|id>
        """;

    private const int MinimumPrefix = 4;

    public static async Task<int> RunAsync(string[] args, IExternalUserStore? store, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (store is null)
        {
            await error.WriteLineAsync("The users of Identity need the queue: set Watcher:Path.").ConfigureAwait(false);
            return 1;
        }

        var verb = args.Length > 0 ? args[0].ToUpperInvariant() : string.Empty;
        if (verb == "LIST")
        {
            return await ListAsync(store, output, ct).ConfigureAwait(false);
        }

        if (args.Length < 2 || verb is not ("BLOCK" or "UNBLOCK" or "PERMISSIONS" or "FORGET"))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var (user, problem) = await FindAsync(store, args[1], ct).ConfigureAwait(false);
        if (user is null)
        {
            await error.WriteLineAsync(problem).ConfigureAwait(false);
            return 1;
        }

        return verb switch
        {
            "BLOCK" => await ChangeAsync(await store.SetDisabledAsync(user.Id, true, ct).ConfigureAwait(false), user, "blocked", output, error).ConfigureAwait(false),
            "UNBLOCK" => await ChangeAsync(await store.SetDisabledAsync(user.Id, false, ct).ConfigureAwait(false), user, "unblocked", output, error).ConfigureAwait(false),
            "FORGET" => await ChangeAsync(await store.DeleteAsync(user.Id, ct).ConfigureAwait(false), user, "forgotten", output, error).ConfigureAwait(false),
            _ => await SetPermissionsAsync(store, user, args, output, error, ct).ConfigureAwait(false),
        };
    }

    private static async Task<int> ListAsync(IExternalUserStore store, TextWriter output, CancellationToken ct)
    {
        var users = await store.ListAsync(ct).ConfigureAwait(false);
        if (users.Count == 0)
        {
            await output.WriteLineAsync("No users of Identity have signed in yet.").ConfigureAwait(false);
            return 0;
        }

        foreach (var user in users)
        {
            var added = UserPermissionNames.Format(user.ExtraPermissions);
            var line = string.Join(
                '\t',
                ShortId(user),
                user.Name,
                "token=" + (user.TokenPermissions == UserPermissions.None ? "-" : UserPermissionNames.Format(user.TokenPermissions)),
                "added=" + (added.Length == 0 ? "-" : added),
                user.Disabled ? "blocked" : "active",
                user.LastSeenAt.ToString("u", CultureInfo.InvariantCulture));
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<int> SetPermissionsAsync(IExternalUserStore store, ExternalUser user, string[] args, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var permissions = UserPermissions.None;
        var wanted = args.Length > 2 ? args[2] : string.Empty;
        if (!string.Equals(wanted, "none", StringComparison.OrdinalIgnoreCase) && !UserPermissionNames.TryParse(wanted, out permissions))
        {
            await error.WriteLineAsync("The permissions must be a list of view, manage, add, admin, or none.").ConfigureAwait(false);
            return 2;
        }

        return await ChangeAsync(await store.SetExtraPermissionsAsync(user.Id, permissions, ct).ConfigureAwait(false), user, "changed", output, error).ConfigureAwait(false);
    }

    private static async Task<int> ChangeAsync(bool done, ExternalUser user, string what, TextWriter output, TextWriter error)
    {
        if (!done)
        {
            await error.WriteLineAsync($"The user '{user.Name}' does not exist any more.").ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"The user '{user.Name}' is {what}.").ConfigureAwait(false);
        return 0;
    }

    private static string ShortId(ExternalUser user) => user.Id.ToString("N", CultureInfo.InvariantCulture)[..8];

    private static async Task<(ExternalUser? User, string Problem)> FindAsync(IExternalUserStore store, string text, CancellationToken ct)
    {
        var users = await store.ListAsync(ct).ConfigureAwait(false);
        var byName = users.Where(user => string.Equals(user.Name, text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1)
        {
            return (byName[0], string.Empty);
        }

        var byId = text.Length >= MinimumPrefix
            ? users.Where(user => user.Id.ToString("N", CultureInfo.InvariantCulture).StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList()
            : [];
        if (byId.Count == 1)
        {
            return (byId[0], string.Empty);
        }

        return byName.Count + byId.Count > 1
            ? (null, $"More than one user matches '{text}': use the id that 'identity list' shows.")
            : (null, $"No user of Identity matches '{text}'.");
    }
}
