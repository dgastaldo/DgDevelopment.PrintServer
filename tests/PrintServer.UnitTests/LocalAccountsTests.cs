using System.Net;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Host;
using PrintServer.Queue.Accounts;
using PrintServer.WebUi;
using PrintServer.WebUi.Authentication;

namespace PrintServer.UnitTests;

public sealed class LocalAccountsTests : IDisposable
{
    private readonly SqliteQueueFixture _queue = new();
    private readonly SqliteUserStore _store;
    private readonly LocalAccounts _accounts;

    public LocalAccountsTests()
    {
        _store = new SqliteUserStore(_queue.Factory);
        _accounts = new LocalAccounts(_store, _queue.Time);
    }

    public void Dispose() => _queue.Dispose();

    private const UserPermissions Everything = UserPermissions.View | UserPermissions.Manage | UserPermissions.Add | UserPermissions.Admin;

    [Fact]
    public void ThePassphraseHasTwentyFourCharactersFromTheSafeAlphabet()
    {
        var passphrase = Passphrase.Generate();

        Assert.Equal(24, passphrase.Length);
        Assert.All(passphrase, character => Assert.Contains(character, Passphrase.Alphabet));
        Assert.DoesNotContain('I', Passphrase.Alphabet);
        Assert.DoesNotContain('O', Passphrase.Alphabet);
        Assert.DoesNotContain('0', Passphrase.Alphabet);
        Assert.DoesNotContain('1', Passphrase.Alphabet);
        Assert.Equal(32, Passphrase.Alphabet.Length);
    }

    [Fact]
    public void TwoPassphrasesAreNeverTheSame() =>
        Assert.NotEqual(Passphrase.Generate(), Passphrase.Generate());

    [Fact]
    public void ThePassphraseIsShownInGroupsOfFour() =>
        Assert.Equal("ABCD-EFGH-JKLM-NPQR-STUV-WXYZ", Passphrase.Format("ABCDEFGHJKLMNPQRSTUVWXYZ"));

    [Fact]
    public void EveryCharacterHasAWordAndTheWordsReadBackTheSameCharacters()
    {
        var passphrase = Passphrase.Alphabet + Passphrase.Alphabet[..0];
        var spelled = NatoAlphabet.Spell(passphrase);

        var words = spelled.Split(' ');
        Assert.Equal(32, words.Length);
        for (var index = 0; index < words.Length; index++)
        {
            Assert.True(NatoAlphabet.TryRead(words[index], out var character));
            Assert.Equal(passphrase[index], character);
        }
    }

    [Theory]
    [InlineData("alpha", 'A')]
    [InlineData("Juliet", 'J')]
    [InlineData("X-ray", 'X')]
    [InlineData("WHISKY", 'W')]
    public void CommonSpellingsOfTheWordsAreAccepted(string word, char expected)
    {
        Assert.True(NatoAlphabet.TryRead(word, out var character));
        Assert.Equal(expected, character);
    }

    [Theory]
    [InlineData("india")]
    [InlineData("oscar")]
    [InlineData("zero")]
    [InlineData("one")]
    [InlineData("hello")]
    public void WordsOfCharactersTheAlphabetDoesNotUseAreRejected(string word) =>
        Assert.False(NatoAlphabet.TryRead(word, out _));

    [Fact]
    public void TheCharactersAreReadWhateverTheSeparatorsAndTheCase()
    {
        var passphrase = Passphrase.Generate();

        Assert.Equal(passphrase, Passphrase.Normalize(Passphrase.Format(passphrase)));
        Assert.Equal(passphrase, Passphrase.Normalize(passphrase.ToUpperInvariant()));
        Assert.Equal(passphrase, Passphrase.Normalize(string.Concat(passphrase.Select(character => char.IsLetter(character) ? char.ToLower(character, System.Globalization.CultureInfo.InvariantCulture) : character))));
        Assert.Equal(passphrase, Passphrase.Normalize("  " + string.Join(' ', passphrase.Select(character => character.ToString())) + " "));
    }

    [Fact]
    public void TheTwentyFourWordsAreReadAsTheSamePassphrase()
    {
        var passphrase = Passphrase.Generate();

        Assert.Equal(passphrase, Passphrase.Normalize(NatoAlphabet.Spell(passphrase)));
        Assert.Equal(passphrase, Passphrase.Normalize(NatoAlphabet.Spell(passphrase).ToUpperInvariant().Replace(' ', ',')));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("TOOSHORT")]
    [InlineData("ABCD-EFGH-JKLM-NPQR-STUV-WXY")]
    [InlineData("ABCD-EFGH-JKLM-NPQR-STUV-WXY0")]
    [InlineData("alfa bravo charlie")]
    public void SomethingThatIsNotAPassphraseIsRefused(string? input) =>
        Assert.Null(Passphrase.Normalize(input));

    [Fact]
    public async Task ACreatedUserSignsInWithThePassphrase()
    {
        var created = await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);

        var result = await _accounts.SignInAsync("daniele", created!.Passphrase, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("daniele", result.User!.Name);
        Assert.Equal(Everything, result.User.Permissions);
        Assert.Equal(_queue.Time.GetUtcNow(), (await _store.FindByNameAsync("daniele", CancellationToken.None))!.LastLoginAt);
    }

    [Fact]
    public async Task ThePassphraseIsNotStoredInTheClear()
    {
        var created = await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);

        var stored = await _store.FindByNameAsync("daniele", CancellationToken.None);

        Assert.DoesNotContain(created!.Passphrase, stored!.PasswordHash, StringComparison.Ordinal);
        Assert.NotEmpty(stored.PasswordHash);
    }

    [Fact]
    public async Task TheNamesDoNotDependOnTheCaseAndAreUnique()
    {
        Assert.NotNull(await _accounts.CreateAsync("Daniele", Everything, CancellationToken.None));

        Assert.Null(await _accounts.CreateAsync("daniele", Everything, CancellationToken.None));
        Assert.NotNull(await _store.FindByNameAsync("DANIELE", CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" daniele")]
    [InlineData("dan iele")]
    [InlineData("dan/iele")]
    public async Task ABadNameIsRefused(string name) =>
        Assert.Null(await _accounts.CreateAsync(name, UserPermissions.View, CancellationToken.None));

    [Fact]
    public async Task AUserNeedsAtLeastOnePermission() =>
        Assert.Null(await _accounts.CreateAsync("daniele", UserPermissions.None, CancellationToken.None));

    [Fact]
    public async Task AWrongPassphraseOrNameIsRefusedTheSameWay()
    {
        await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);

        var wrong = await _accounts.SignInAsync("daniele", Passphrase.Generate(), CancellationToken.None);
        var unknown = await _accounts.SignInAsync("someone", Passphrase.Generate(), CancellationToken.None);
        var empty = await _accounts.SignInAsync("daniele", null, CancellationToken.None);

        Assert.Equal(SignInOutcome.Failed, wrong.Outcome);
        Assert.Equal(SignInOutcome.Failed, unknown.Outcome);
        Assert.Equal(SignInOutcome.Failed, empty.Outcome);
        Assert.Null(wrong.User);
    }

    [Fact]
    public async Task TooManyWrongAttemptsLockTheUserForAWhile()
    {
        var created = await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);
        for (var attempt = 1; attempt < LocalAccounts.MaxFailures; attempt++)
        {
            Assert.Equal(SignInOutcome.Failed, (await _accounts.SignInAsync("daniele", Passphrase.Generate(), CancellationToken.None)).Outcome);
        }

        Assert.Equal(SignInOutcome.LockedOut, (await _accounts.SignInAsync("daniele", Passphrase.Generate(), CancellationToken.None)).Outcome);
        Assert.Equal(SignInOutcome.LockedOut, (await _accounts.SignInAsync("daniele", created!.Passphrase, CancellationToken.None)).Outcome);

        _queue.Time.Advance(LocalAccounts.LockDuration + TimeSpan.FromSeconds(1));

        Assert.True((await _accounts.SignInAsync("daniele", created.Passphrase, CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task AGoodSignInClearsTheWrongAttempts()
    {
        var created = await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);
        await _accounts.SignInAsync("daniele", Passphrase.Generate(), CancellationToken.None);
        await _accounts.SignInAsync("daniele", created!.Passphrase, CancellationToken.None);

        Assert.Equal(0, (await _store.FindByNameAsync("daniele", CancellationToken.None))!.FailedAttempts);
    }

    [Fact]
    public async Task ResettingGivesANewPassphraseAndRemovesTheLock()
    {
        var created = await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);
        for (var attempt = 0; attempt < LocalAccounts.MaxFailures; attempt++)
        {
            await _accounts.SignInAsync("daniele", Passphrase.Generate(), CancellationToken.None);
        }

        var fresh = await _accounts.ResetAsync("daniele", CancellationToken.None);

        Assert.NotNull(fresh);
        Assert.NotEqual(created!.Passphrase, fresh);
        Assert.False((await _accounts.SignInAsync("daniele", created.Passphrase, CancellationToken.None)).Succeeded);
        Assert.True((await _accounts.SignInAsync("daniele", fresh, CancellationToken.None)).Succeeded);
        Assert.Null(await _accounts.ResetAsync("nobody", CancellationToken.None));
    }

    [Fact]
    public async Task ADisabledUserCannotSignIn()
    {
        var created = await _accounts.CreateAsync("daniele", Everything, CancellationToken.None);
        var user = await _store.FindByNameAsync("daniele", CancellationToken.None);
        await _store.SetDisabledAsync(user!.Id, true, CancellationToken.None);

        Assert.False((await _accounts.SignInAsync("daniele", created!.Passphrase, CancellationToken.None)).Succeeded);

        await _store.SetDisabledAsync(user.Id, false, CancellationToken.None);
        Assert.True((await _accounts.SignInAsync("daniele", created.Passphrase, CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task TheStoreListsCountsChangesAndDeletes()
    {
        await _accounts.CreateAsync("beta", UserPermissions.View, CancellationToken.None);
        await _accounts.CreateAsync("alfa", UserPermissions.View, CancellationToken.None);
        var alfa = await _store.FindByNameAsync("alfa", CancellationToken.None);

        Assert.Equal(["alfa", "beta"], (await _store.ListAsync(CancellationToken.None)).Select(user => user.Name));
        Assert.Equal(2, await _store.CountAsync(CancellationToken.None));
        Assert.True(await _store.SetPermissionsAsync(alfa!.Id, UserPermissions.Manage, CancellationToken.None));
        Assert.Equal(UserPermissions.Manage, (await _store.FindByNameAsync("alfa", CancellationToken.None))!.Permissions);
        Assert.True(await _store.DeleteAsync(alfa.Id, CancellationToken.None));
        Assert.False(await _store.DeleteAsync(alfa.Id, CancellationToken.None));
        Assert.Equal(1, await _store.CountAsync(CancellationToken.None));
    }

    [Fact]
    public void PermissionsAreWrittenAndReadAsNames()
    {
        Assert.Equal("view,manage,add,admin", UserPermissionNames.Format(Everything));
        Assert.True(UserPermissionNames.TryParse("View, ADD", out var parsed));
        Assert.Equal(UserPermissions.View | UserPermissions.Add, parsed);
        Assert.False(UserPermissionNames.TryParse("view,root", out _));
        Assert.False(UserPermissionNames.TryParse("", out _));
    }

    private async Task<(int Code, string Out, string Error)> RunCommandAsync(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await UserCommand.RunAsync(args, _accounts, _store, output, error, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task TheCommandCreatesASuperadminAndShowsThePassphraseOnce()
    {
        var (code, output, _) = await RunCommandAsync("create", "daniele", "--superadmin");

        Assert.Equal(0, code);
        var user = await _store.FindByNameAsync("daniele", CancellationToken.None);
        Assert.Equal(Everything, user!.Permissions);
        var line = output.Split('\n').First(text => text.StartsWith("Passphrase: ", StringComparison.Ordinal));
        var passphrase = Passphrase.Normalize(line["Passphrase: ".Length..]);
        Assert.NotNull(passphrase);
        Assert.Contains(NatoAlphabet.Spell(passphrase), output, StringComparison.Ordinal);
        Assert.True((await _accounts.SignInAsync("daniele", passphrase, CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task AUserCreatedWithoutOptionsCanViewManageAndAddButNotAdminister()
    {
        await RunCommandAsync("create", "mario");

        Assert.Equal(UserPermissions.View | UserPermissions.Manage | UserPermissions.Add, (await _store.FindByNameAsync("mario", CancellationToken.None))!.Permissions);
    }

    [Fact]
    public async Task TheCommandTakesThePermissionsFromTheOptions()
    {
        await RunCommandAsync("create", "viewer", "--permissions", "view");

        Assert.Equal(UserPermissions.View, (await _store.FindByNameAsync("viewer", CancellationToken.None))!.Permissions);
        Assert.Equal(2, (await RunCommandAsync("create", "other", "--permissions", "root")).Code);
    }

    [Fact]
    public async Task TheCommandRefusesADuplicateAndABadName()
    {
        await RunCommandAsync("create", "daniele");

        var duplicate = await RunCommandAsync("create", "daniele");
        var bad = await RunCommandAsync("create", "bad name");

        Assert.Equal(1, duplicate.Code);
        Assert.Contains("already exists", duplicate.Error, StringComparison.Ordinal);
        Assert.Equal(2, bad.Code);
    }

    [Fact]
    public async Task TheCommandResetsListsDisablesEnablesAndDeletes()
    {
        await RunCommandAsync("create", "daniele");

        Assert.Equal(0, (await RunCommandAsync("reset", "daniele")).Code);
        Assert.Contains("daniele", (await RunCommandAsync("list")).Out, StringComparison.Ordinal);
        Assert.Equal(0, (await RunCommandAsync("disable", "daniele")).Code);
        Assert.Contains("disabled", (await RunCommandAsync("list")).Out, StringComparison.Ordinal);
        Assert.Equal(0, (await RunCommandAsync("enable", "daniele")).Code);
        Assert.Equal(0, (await RunCommandAsync("delete", "daniele")).Code);
        Assert.Contains("No users", (await RunCommandAsync("list")).Out, StringComparison.Ordinal);
        Assert.Equal(1, (await RunCommandAsync("reset", "daniele")).Code);
        Assert.Equal(1, (await RunCommandAsync("delete", "daniele")).Code);
    }

    [Fact]
    public async Task TheCommandShowsTheUsageForSomethingItDoesNotKnow()
    {
        Assert.Equal(2, (await RunCommandAsync()).Code);
        Assert.Equal(2, (await RunCommandAsync("create")).Code);
        Assert.Equal(2, (await RunCommandAsync("fly", "away")).Code);
    }

    [Fact]
    public void LoopbackAddressesAreAlwaysAllowed()
    {
        var access = new NetworkAccess(Options.Create(new WebUiOptions()), _queue.Time, () => []);

        Assert.True(access.IsAllowed(IPAddress.Loopback));
        Assert.True(access.IsAllowed(IPAddress.IPv6Loopback));
        Assert.True(access.IsAllowed(IPAddress.Loopback.MapToIPv6()));
        Assert.True(access.IsAllowed(null));
        Assert.False(access.IsAllowed(IPAddress.Parse("192.168.1.20")));
    }

    [Fact]
    public void WithoutAListTheNetworksOfTheComputerAreAllowed()
    {
        var access = new NetworkAccess(
            Options.Create(new WebUiOptions()),
            _queue.Time,
            () => [NetworkAccess.Subnet(IPAddress.Parse("192.168.1.50"), 24)]);

        Assert.True(access.IsAutomatic);
        Assert.True(access.IsAllowed(IPAddress.Parse("192.168.1.200")));
        Assert.True(access.IsAllowed(IPAddress.Parse("192.168.1.200").MapToIPv6()));
        Assert.False(access.IsAllowed(IPAddress.Parse("192.168.2.1")));
        Assert.False(access.IsAllowed(IPAddress.Parse("8.8.8.8")));
    }

    [Fact]
    public void AConfiguredListReplacesTheNetworksOfTheComputer()
    {
        var options = new WebUiOptions();
        options.AllowedNetworks.Add("10.0.0.0/8");
        var access = new NetworkAccess(Options.Create(options), _queue.Time, () => [NetworkAccess.Subnet(IPAddress.Parse("192.168.1.50"), 24)]);

        Assert.False(access.IsAutomatic);
        Assert.True(access.IsAllowed(IPAddress.Parse("10.20.30.40")));
        Assert.False(access.IsAllowed(IPAddress.Parse("192.168.1.200")));
    }

    [Fact]
    public void ABadNetworkInTheListIsAnError()
    {
        var options = new WebUiOptions();
        options.AllowedNetworks.Add("not a network");

        Assert.Throws<FormatException>(() => new NetworkAccess(Options.Create(options), _queue.Time, () => []));
    }

    [Theory]
    [InlineData("192.168.1.50", 24, "192.168.1.0/24")]
    [InlineData("10.1.2.3", 8, "10.0.0.0/8")]
    [InlineData("172.16.5.9", 20, "172.16.0.0/20")]
    [InlineData("192.168.1.50", 32, "192.168.1.50/32")]
    [InlineData("fe80::1234:5678", 64, "fe80::/64")]
    public void TheSubnetIsTheAddressWithoutTheHostBits(string address, int prefix, string expected) =>
        Assert.Equal(expected, NetworkAccess.Subnet(IPAddress.Parse(address), prefix).ToString());

    [Fact]
    public void TheNetworksOfTheListAreCachedForAShortTime()
    {
        var calls = 0;
        var access = new NetworkAccess(Options.Create(new WebUiOptions()), _queue.Time, () =>
        {
            calls++;
            return [NetworkAccess.Subnet(IPAddress.Parse("192.168.1.50"), 24)];
        });

        access.IsAllowed(IPAddress.Parse("192.168.1.1"));
        access.IsAllowed(IPAddress.Parse("192.168.1.2"));
        Assert.Equal(1, calls);

        _queue.Time.Advance(TimeSpan.FromMinutes(1));
        access.IsAllowed(IPAddress.Parse("192.168.1.3"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void TheNetworksOfThisComputerCanBeRead() =>
        Assert.NotNull(NetworkAccess.LocalNetworks());

    [Fact]
    public void TooManyFailuresFromOneAddressAreBlockedForAWhile()
    {
        var throttle = new LoginThrottle(_queue.Time);
        for (var attempt = 0; attempt < LoginThrottle.MaxFailures; attempt++)
        {
            Assert.False(throttle.IsBlocked("10.0.0.5"));
            throttle.RecordFailure("10.0.0.5");
        }

        Assert.True(throttle.IsBlocked("10.0.0.5"));
        Assert.False(throttle.IsBlocked("10.0.0.6"));

        _queue.Time.Advance(LoginThrottle.Window + TimeSpan.FromSeconds(1));
        Assert.False(throttle.IsBlocked("10.0.0.5"));
        throttle.RecordFailure("10.0.0.5");
        Assert.False(throttle.IsBlocked("10.0.0.5"));
    }

    [Fact]
    public void AGoodSignInClearsTheFailuresOfTheAddress()
    {
        var throttle = new LoginThrottle(_queue.Time);
        for (var attempt = 0; attempt < LoginThrottle.MaxFailures; attempt++)
        {
            throttle.RecordFailure("10.0.0.5");
        }

        throttle.Reset("10.0.0.5");

        Assert.False(throttle.IsBlocked("10.0.0.5"));
    }
}
