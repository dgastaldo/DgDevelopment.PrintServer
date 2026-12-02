using PrintServer.Core.Accounts;
using PrintServer.Queue.Accounts;

namespace PrintServer.Host;

internal static class UserCommand
{
    public const string Usage = """
        Usage: PrintServer.Host user <command>
          create <name> [--superadmin | --permissions view,manage,add,admin]
          reset <name>        new passphrase
          list
          disable <name>
          enable <name>
          delete <name>
        """ + "\n" + IdentityUserCommand.Usage;

    public static async Task<int> RunAsync(string[] args, LocalAccounts accounts, IUserStore store, TextWriter output, TextWriter error, CancellationToken ct, IExternalUserStore? external = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length == 0)
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var name = args.Length > 1 ? args[1] : null;
        switch (args[0].ToUpperInvariant())
        {
            case "IDENTITY":
                return await IdentityUserCommand.RunAsync(args[1..], external, output, error, ct).ConfigureAwait(false);
            case "LIST":
                return await ListAsync(store, output, ct).ConfigureAwait(false);
            case "CREATE" when name is not null:
                return await CreateAsync(accounts, name, args[2..], output, error, ct).ConfigureAwait(false);
            case "RESET" when name is not null:
                return await ResetAsync(accounts, name, output, error, ct).ConfigureAwait(false);
            case "DISABLE" when name is not null:
                return await ChangeAsync(store, name, user => store.SetDisabledAsync(user.Id, true, ct), "disabled", output, error, ct).ConfigureAwait(false);
            case "ENABLE" when name is not null:
                return await ChangeAsync(store, name, user => store.SetDisabledAsync(user.Id, false, ct), "enabled", output, error, ct).ConfigureAwait(false);
            case "DELETE" when name is not null:
                return await ChangeAsync(store, name, user => store.DeleteAsync(user.Id, ct), "deleted", output, error, ct).ConfigureAwait(false);
            default:
                await error.WriteLineAsync(Usage).ConfigureAwait(false);
                return 2;
        }
    }

    private static async Task<int> ListAsync(IUserStore store, TextWriter output, CancellationToken ct)
    {
        var users = await store.ListAsync(ct).ConfigureAwait(false);
        if (users.Count == 0)
        {
            await output.WriteLineAsync("No users.").ConfigureAwait(false);
            return 0;
        }

        foreach (var user in users)
        {
            await output.WriteLineAsync($"{user.Name}\t{UserPermissionNames.Format(user.Permissions)}\t{(user.Disabled ? "disabled" : "active")}").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<int> CreateAsync(LocalAccounts accounts, string name, string[] options, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var permissions = UserPermissions.View | UserPermissions.Manage | UserPermissions.Add;
        var remaining = new Queue<string>(options);
        while (remaining.Count > 0)
        {
            var option = remaining.Dequeue();
            if (string.Equals(option, "--superadmin", StringComparison.Ordinal))
            {
                permissions = UserPermissions.View | UserPermissions.Manage | UserPermissions.Add | UserPermissions.Admin;
            }
            else if (string.Equals(option, "--permissions", StringComparison.Ordinal) && remaining.Count > 0)
            {
                if (!UserPermissionNames.TryParse(remaining.Dequeue(), out permissions))
                {
                    await error.WriteLineAsync("The permissions must be a list of view, manage, add, admin.").ConfigureAwait(false);
                    return 2;
                }
            }
            else
            {
                await error.WriteLineAsync(Usage).ConfigureAwait(false);
                return 2;
            }
        }

        if (!LocalAccounts.IsValidName(name))
        {
            await error.WriteLineAsync("The name can have letters, digits and . _ - @ (up to 64 characters).").ConfigureAwait(false);
            return 2;
        }

        var created = await accounts.CreateAsync(name, permissions, ct).ConfigureAwait(false);
        if (created is null)
        {
            await error.WriteLineAsync($"The user '{name}' already exists.").ConfigureAwait(false);
            return 1;
        }

        await PrintAsync(output, created.User.Name, created.Passphrase).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> ResetAsync(LocalAccounts accounts, string name, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var passphrase = await accounts.ResetAsync(name, ct).ConfigureAwait(false);
        if (passphrase is null)
        {
            await error.WriteLineAsync($"The user '{name}' does not exist.").ConfigureAwait(false);
            return 1;
        }

        await PrintAsync(output, name, passphrase).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> ChangeAsync(
        IUserStore store,
        string name,
        Func<LocalUser, Task<bool>> change,
        string done,
        TextWriter output,
        TextWriter error,
        CancellationToken ct)
    {
        var user = await store.FindByNameAsync(name, ct).ConfigureAwait(false);
        if (user is null || !await change(user).ConfigureAwait(false))
        {
            await error.WriteLineAsync($"The user '{name}' does not exist.").ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"The user '{name}' is {done}.").ConfigureAwait(false);
        return 0;
    }

    private static async Task PrintAsync(TextWriter output, string name, string passphrase)
    {
        await output.WriteLineAsync($"User: {name}").ConfigureAwait(false);
        await output.WriteLineAsync($"Passphrase: {Passphrase.Format(passphrase)}").ConfigureAwait(false);
        await output.WriteLineAsync($"In the NATO alphabet: {NatoAlphabet.Spell(passphrase)}").ConfigureAwait(false);
        await output.WriteLineAsync("Write it down now: it is shown only once and cannot be recovered (use 'reset' for a new one).").ConfigureAwait(false);
    }
}
