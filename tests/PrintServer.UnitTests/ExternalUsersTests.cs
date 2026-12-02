using System.Security.Claims;
using PrintServer.Host;
using PrintServer.Core.Accounts;
using PrintServer.Queue.Accounts;
using PrintServer.WebUi;
using PrintServer.WebUi.Authentication;

namespace PrintServer.UnitTests;

public sealed class ExternalUsersTests : IDisposable
{
    private const string Issuer = "https://identity.example";
    private readonly SqliteQueueFixture _queue = new();
    private readonly SqliteExternalUserStore _store;

    public ExternalUsersTests() => _store = new SqliteExternalUserStore(_queue.Factory);

    public void Dispose() => _queue.Dispose();

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheFirstSignInRemembersTheUserAndTheNextOneKeepsWhatTheAdministratorSet()
    {
        var first = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);
        await _store.SetExtraPermissionsAsync(first.Id, UserPermissions.Manage, CancellationToken.None);
        await _store.SetDisabledAsync(first.Id, true, CancellationToken.None);

        var again = await _store.RecordSignInAsync(Issuer, "u1", "Mario Rossi", UserPermissions.View | UserPermissions.Add, Now.AddHours(1), CancellationToken.None);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Mario Rossi", again.Name);
        Assert.Equal(UserPermissions.View | UserPermissions.Add, again.TokenPermissions);
        Assert.Equal(UserPermissions.Manage, again.ExtraPermissions);
        Assert.True(again.Disabled);
        Assert.Equal(Now, again.FirstSeenAt);
        Assert.Equal(Now.AddHours(1), again.LastSeenAt);
        Assert.Equal(UserPermissions.View | UserPermissions.Add | UserPermissions.Manage, again.Effective);
        Assert.Single(await _store.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TheSameSubjectOfAnotherProviderIsAnotherUser()
    {
        await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);
        await _store.RecordSignInAsync("https://other.example", "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);

        Assert.Equal(2, (await _store.ListAsync(CancellationToken.None)).Count);
    }

    [Fact]
    public async Task TwoFirstSignInsAtOnceMakeOneUser()
    {
        var tasks = Enumerable.Range(0, 4).Select(_ => _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None));

        var users = await Task.WhenAll(tasks);

        Assert.Single(users.Select(user => user.Id).Distinct());
        Assert.Single(await _store.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AUserCanBeChangedBlockedAndForgotten()
    {
        var user = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);

        Assert.True(await _store.SetExtraPermissionsAsync(user.Id, UserPermissions.Admin, CancellationToken.None));
        Assert.True(await _store.SetDisabledAsync(user.Id, true, CancellationToken.None));
        var changed = Assert.Single(await _store.ListAsync(CancellationToken.None));
        Assert.True(await _store.DeleteAsync(user.Id, CancellationToken.None));

        Assert.Equal(UserPermissions.Admin, changed.ExtraPermissions);
        Assert.True(changed.Disabled);
        Assert.Empty(await _store.ListAsync(CancellationToken.None));
        Assert.False(await _store.SetDisabledAsync(user.Id, false, CancellationToken.None));
        Assert.False(await _store.SetExtraPermissionsAsync(user.Id, UserPermissions.View, CancellationToken.None));
        Assert.False(await _store.DeleteAsync(user.Id, CancellationToken.None));
    }

    [Theory]
    [InlineData("", "u1", "n")]
    [InlineData(Issuer, "", "n")]
    [InlineData(Issuer, "u1", "")]
    public async Task ASignInWithoutIssuerSubjectOrNameIsRefused(string issuer, string subject, string name) =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => _store.RecordSignInAsync(issuer, subject, name, UserPermissions.View, Now, CancellationToken.None));

    private static ClaimsIdentity IdentityOf(string? issuer = Issuer, string? subject = "u1", string? name = "Mario")
    {
        var claims = new List<Claim>();
        if (issuer is not null)
        {
            claims.Add(new Claim("iss", issuer));
        }

        if (subject is not null)
        {
            claims.Add(new Claim("sub", subject));
        }

        if (name is not null)
        {
            claims.Add(new Claim("name", name));
        }

        return new ClaimsIdentity(claims, "test", "name", ClaimTypes.Role);
    }

    private static Claim Permission(string value) => new(WebUiPermissions.ClaimType, value);

    [Fact]
    public async Task ASignInGetsTheProviderClaimTheTokenPermissionsAndWhatWasAddedHere()
    {
        var options = new WebUiOptions();
        var first = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.None, Now, CancellationToken.None);
        await _store.SetExtraPermissionsAsync(first.Id, UserPermissions.Admin | UserPermissions.View, CancellationToken.None);
        var identity = IdentityOf();

        var allowed = await IdentityUsers.ApplyAsync(identity, [Permission(options.ViewPermission)], options, _store, TimeProvider.System, CancellationToken.None);

        Assert.True(allowed);
        Assert.Equal(WebUiPermissions.IdentityProvider, identity.FindFirst(WebUiPermissions.ProviderClaimType)!.Value);
        var granted = identity.FindAll(WebUiPermissions.ClaimType).Select(claim => claim.Value).ToList();
        Assert.Equal([options.ViewPermission, options.AdminPermission], granted);
        var stored = Assert.Single(await _store.ListAsync(CancellationToken.None));
        Assert.Equal(UserPermissions.View, stored.TokenPermissions);
    }

    [Fact]
    public async Task ABlockedUserIsTurnedAway()
    {
        var options = new WebUiOptions();
        var user = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);
        await _store.SetDisabledAsync(user.Id, true, CancellationToken.None);

        var allowed = await IdentityUsers.ApplyAsync(IdentityOf(), [Permission(options.ViewPermission)], options, _store, TimeProvider.System, CancellationToken.None);

        Assert.False(allowed);
    }

    [Theory]
    [InlineData(null, "u1")]
    [InlineData(Issuer, null)]
    public async Task WithoutIssuerOrSubjectTheUserIsNotRemembered(string? issuer, string? subject)
    {
        var options = new WebUiOptions();
        var identity = IdentityOf(issuer, subject);

        var allowed = await IdentityUsers.ApplyAsync(identity, [Permission(options.ViewPermission)], options, _store, TimeProvider.System, CancellationToken.None);

        Assert.True(allowed);
        Assert.Empty(await _store.ListAsync(CancellationToken.None));
        Assert.NotNull(identity.FindFirst(WebUiPermissions.ProviderClaimType));
    }

    [Fact]
    public async Task WithoutAStoreTheTokenPermissionsAreEnough()
    {
        var options = new WebUiOptions();
        var identity = IdentityOf(name: null);

        var allowed = await IdentityUsers.ApplyAsync(identity, [Permission(options.ManagePermission)], options, null, TimeProvider.System, CancellationToken.None);

        Assert.True(allowed);
        Assert.Equal([options.ManagePermission], identity.FindAll(WebUiPermissions.ClaimType).Select(claim => claim.Value));
    }

    [Fact]
    public async Task ANamelessUserIsKnownBySubjectAndOnePermissionIsNotAddedTwice()
    {
        var options = new WebUiOptions();
        var first = await _store.RecordSignInAsync(Issuer, "u1", "u1", UserPermissions.None, Now, CancellationToken.None);
        await _store.SetExtraPermissionsAsync(first.Id, UserPermissions.View, CancellationToken.None);
        var identity = IdentityOf(name: null);

        await IdentityUsers.ApplyAsync(identity, [Permission(options.ViewPermission)], options, _store, TimeProvider.System, CancellationToken.None);

        Assert.Equal("u1", Assert.Single(await _store.ListAsync(CancellationToken.None)).Name);
        Assert.Single(identity.FindAll(WebUiPermissions.ClaimType));
    }

    [Fact]
    public void ThePermissionNamesFollowTheConfiguration()
    {
        var options = new WebUiOptions { ViewPermission = "v", AdminPermission = "a" };

        var flags = PermissionNames.FromValues(["v", "a", "unknown"], options);
        var values = PermissionNames.ToValues(UserPermissions.View | UserPermissions.Admin, options).ToList();

        Assert.Equal(UserPermissions.View | UserPermissions.Admin, flags);
        Assert.Equal(["v", "a"], values);
    }

    private async Task<(int Code, string Output, string Error)> CliAsync(params string[] args)
    {
        var users = new SqliteUserStore(_queue.Factory);
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await UserCommand.RunAsync(["identity", .. args], new LocalAccounts(users, _queue.Time), users, output, error, CancellationToken.None, _store);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task TheCommandLineListsBlocksGivesPermissionsAndForgets()
    {
        var mario = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);

        await _store.DeleteAsync(mario.Id, CancellationToken.None);
        var none = await CliAsync("list");
        mario = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);
        var id = mario.Id.ToString("N")[..8];
        var listed = await CliAsync("list");
        var blocked = await CliAsync("block", "mario");
        var unblocked = await CliAsync("unblock", id);
        var changed = await CliAsync("permissions", "Mario", "manage,admin");
        var added = (await _store.ListAsync(CancellationToken.None))[0].ExtraPermissions;
        var cleared = await CliAsync("permissions", "Mario", "none");
        var forgotten = await CliAsync("forget", id);

        Assert.Contains("No users of Identity", none.Output, StringComparison.Ordinal);
        Assert.Contains("Mario", listed.Output, StringComparison.Ordinal);
        Assert.Contains("token=view", listed.Output, StringComparison.Ordinal);
        Assert.Contains("added=-", listed.Output, StringComparison.Ordinal);
        Assert.Contains("is blocked", blocked.Output, StringComparison.Ordinal);
        Assert.Contains("is unblocked", unblocked.Output, StringComparison.Ordinal);
        Assert.Contains("is changed", changed.Output, StringComparison.Ordinal);
        Assert.Equal(UserPermissions.Manage | UserPermissions.Admin, added);
        Assert.Equal(0, cleared.Code);
        Assert.Contains("is forgotten", forgotten.Output, StringComparison.Ordinal);
        Assert.Empty(await _store.ListAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(new[] { "block" }, 2)]
    [InlineData(new[] { "nothing", "x" }, 2)]
    [InlineData(new[] { "block", "nobody" }, 1)]
    [InlineData(new[] { "block", "ab" }, 1)]
    [InlineData(new[] { "permissions", "Mario", "everything" }, 2)]
    [InlineData(new[] { "permissions", "Mario" }, 2)]
    public async Task TheCommandLineRefusesWhatItCannotDo(string[] args, int expected)
    {
        await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);

        var result = await CliAsync(args);

        Assert.Equal(expected, result.Code);
        Assert.NotEqual(string.Empty, result.Error);
    }

    [Fact]
    public async Task TwoUsersWithTheSameNameNeedTheId()
    {
        var first = await _store.RecordSignInAsync(Issuer, "u1", "Mario", UserPermissions.View, Now, CancellationToken.None);
        await _store.RecordSignInAsync("https://other.example", "u9", "Mario", UserPermissions.View, Now, CancellationToken.None);

        var byName = await CliAsync("block", "Mario");
        var byId = await CliAsync("block", first.Id.ToString("N")[..8]);

        Assert.Equal(1, byName.Code);
        Assert.Contains("More than one", byName.Error, StringComparison.Ordinal);
        Assert.Equal(0, byId.Code);
    }

    [Fact]
    public async Task WithoutTheQueueTheCommandSaysSo()
    {
        var users = new SqliteUserStore(_queue.Factory);
        var error = new StringWriter();

        var code = await UserCommand.RunAsync(["identity", "list"], new LocalAccounts(users, _queue.Time), users, new StringWriter(), error, CancellationToken.None);

        Assert.Equal(1, code);
        Assert.Contains("Watcher:Path", error.ToString(), StringComparison.Ordinal);
    }
}
