using Microsoft.AspNetCore.Identity;
using PrintServer.Core.Accounts;

namespace PrintServer.Queue.Accounts;

public enum SignInOutcome
{
    Succeeded,
    Failed,
    LockedOut,
}

public sealed record SignInResult(SignInOutcome Outcome, LocalUser? User)
{
    public bool Succeeded => Outcome == SignInOutcome.Succeeded;
}

public sealed record CreatedAccount(LocalUser User, string Passphrase);

public sealed class LocalAccounts(IUserStore store, TimeProvider time)
{
    public const int MaxFailures = 5;

    public const int MaxNameLength = 64;

    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private static readonly PasswordHasher<object> Hasher = new();

    private static readonly object HasherUser = new();

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= MaxNameLength
        && name.Trim() == name
        && name.All(character => char.IsLetterOrDigit(character) || character is '.' or '_' or '-' or '@');

    public async Task<CreatedAccount?> CreateAsync(string name, UserPermissions permissions, CancellationToken ct)
    {
        if (!IsValidName(name) || permissions == UserPermissions.None)
        {
            return null;
        }

        var passphrase = Passphrase.Generate();
        var user = new LocalUser(Guid.NewGuid(), name, Hash(passphrase), permissions, time.GetUtcNow(), null, 0, null, false);
        return await store.TryCreateAsync(user, ct).ConfigureAwait(false) ? new CreatedAccount(user, passphrase) : null;
    }

    public async Task<string?> ResetAsync(string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        var user = await store.FindByNameAsync(name, ct).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        var passphrase = Passphrase.Generate();
        return await store.SetPasswordHashAsync(user.Id, Hash(passphrase), ct).ConfigureAwait(false) ? passphrase : null;
    }

    public async Task<SignInResult> SignInAsync(string? name, string? input, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var user = string.IsNullOrWhiteSpace(name) ? null : await store.FindByNameAsync(name.Trim(), ct).ConfigureAwait(false);
        var passphrase = Passphrase.Normalize(input);
        if (user is null)
        {
            Hasher.VerifyHashedPassword(HasherUser, DummyHash, passphrase ?? string.Empty);
            return new SignInResult(SignInOutcome.Failed, null);
        }

        if (user.Disabled)
        {
            return new SignInResult(SignInOutcome.Failed, null);
        }

        if (user.LockedUntil is { } until && until > now)
        {
            return new SignInResult(SignInOutcome.LockedOut, null);
        }

        if (passphrase is null)
        {
            return await FailAsync(user, now, ct).ConfigureAwait(false);
        }

        var verdict = Hasher.VerifyHashedPassword(HasherUser, user.PasswordHash, passphrase);
        if (verdict == PasswordVerificationResult.Failed)
        {
            return await FailAsync(user, now, ct).ConfigureAwait(false);
        }

        if (verdict == PasswordVerificationResult.SuccessRehashNeeded)
        {
            await store.SetPasswordHashAsync(user.Id, Hash(passphrase), ct).ConfigureAwait(false);
        }

        await store.RecordSuccessAsync(user.Id, now, ct).ConfigureAwait(false);
        return new SignInResult(SignInOutcome.Succeeded, user);
    }

    private async Task<SignInResult> FailAsync(LocalUser user, DateTimeOffset now, CancellationToken ct)
    {
        var attempts = user.FailedAttempts + 1;
        var locked = attempts >= MaxFailures;
        await store.RecordFailureAsync(user.Id, locked ? 0 : attempts, locked ? now + LockDuration : null, ct).ConfigureAwait(false);
        return new SignInResult(locked ? SignInOutcome.LockedOut : SignInOutcome.Failed, null);
    }

    private static readonly string DummyHash = Hasher.HashPassword(HasherUser, Passphrase.Generate());

    private static string Hash(string passphrase) => Hasher.HashPassword(HasherUser, passphrase);
}
