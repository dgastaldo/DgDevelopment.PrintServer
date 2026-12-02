using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Queue.Accounts;
using PrintServer.WebUi;
using PrintServer.WebUi.Authentication;

namespace PrintServer.UnitTests.WebUi;

public sealed partial class UserAdministrationTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"printserver-users-{Guid.NewGuid():N}");
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public UserAdministrationTests() => Directory.CreateDirectory(Path.Combine(_folder, "inbox"));

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class RemoteAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                context.Connection.RemoteIpAddress ??= IPAddress.Parse("10.0.0.5");

                return pipeline(context);
            });
            next(app);
        };
    }

    private sealed class FakeNavigation : NavigationManager
    {
        public FakeNavigation() => Initialize("http://localhost/", "http://localhost/users");
    }

    private sealed class FakeAuthentication(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private WebApplicationFactory<Program> Create()
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("WebUi:LocalLogin", "true");
            builder.UseSetting("Watcher:Path", Path.Combine(_folder, "inbox"));
            builder.UseSetting("Queue:DatabasePath", Path.Combine(_folder, "queue.db"));
            builder.UseSetting("WebUi:AllowedNetworks:0", "0.0.0.0/0");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddressFilter()));
        });
        _factories.Add(factory);
        return factory;
    }

    private static UserAdministration AdministrationFor(WebApplicationFactory<Program> factory, params string[] permissions)
    {
        var identity = new ClaimsIdentity(permissions.Select(permission => new Claim(WebUiPermissions.ClaimType, permission)), "test");
        return new UserAdministration(
            new FakeAuthentication(new ClaimsPrincipal(identity)),
            factory.Services.GetRequiredService<IAuthorizationService>(),
            factory.Services,
            factory.Services.GetRequiredService<IOptions<WebUiOptions>>(),
            new UiText(new FakeNavigation()));
    }

    [GeneratedRegex("name=\"(?<name>[^\"]+)\" value=\"(?<value>[^\"]+)\"")]
    private static partial Regex HiddenField();

    private static async Task SignInAsync(HttpClient client, string name, string passphrase)
    {
        var page = await client.GetStringAsync(new Uri("/login", UriKind.Relative));
        var token = HiddenField().Match(page);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [token.Groups["name"].Value] = WebUtility.HtmlDecode(token.Groups["value"].Value),
            ["returnUrl"] = "/",
            ["name"] = name,
            ["passphrase"] = passphrase,
        });
        var response = await client.PostAsync(new Uri("/login", UriKind.Relative), form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private const string Admin = "printserver.admin";

    [Fact]
    public async Task AnAdministratorSeesTheUsersPageInBothLanguagesAndOthersDoNot()
    {
        var factory = Create();
        var accounts = factory.Services.GetRequiredService<LocalAccounts>();
        var boss = await accounts.CreateAsync("boss", UserPermissions.View | UserPermissions.Admin, CancellationToken.None);
        var viewer = await accounts.CreateAsync("viewer", UserPermissions.View, CancellationToken.None);
        var options = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true };
        using var adminClient = factory.CreateClient(options);
        using var viewerClient = factory.CreateClient(options);
        await SignInAsync(adminClient, "boss", boss!.Passphrase);
        await SignInAsync(viewerClient, "viewer", viewer!.Passphrase);

        var english = await adminClient.GetStringAsync(new Uri("/users", UriKind.Relative));
        var italian = await adminClient.GetStringAsync(new Uri("/it/users", UriKind.Relative));
        var denied = await viewerClient.GetAsync(new Uri("/users", UriKind.Relative));
        var deniedBody = await denied.Content.ReadAsStringAsync();

        Assert.Contains("New user", english, StringComparison.Ordinal);
        Assert.Contains("viewer", english, StringComparison.Ordinal);
        Assert.Contains("Nuovo utente", italian, StringComparison.Ordinal);
        Assert.DoesNotContain("New user", deniedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyAnAdministratorCanChangeUsers()
    {
        var factory = Create();
        var administration = AdministrationFor(factory, "printserver.view", "printserver.manage");

        var created = await administration.CreateAsync("someone", UserPermissions.View, CancellationToken.None);
        var listed = await administration.ListAsync(CancellationToken.None);

        Assert.False(created.Succeeded);
        Assert.Empty(listed);
    }

    [Fact]
    public async Task AnAdministratorCreatesResetsChangesDisablesAndDeletesUsers()
    {
        var factory = Create();
        var administration = AdministrationFor(factory, Admin);
        var accounts = factory.Services.GetRequiredService<LocalAccounts>();

        var created = await administration.CreateAsync(" anna ", UserPermissions.View | UserPermissions.Add, CancellationToken.None);
        var list = await administration.ListAsync(CancellationToken.None);
        var anna = list.Single(user => user.Name == "anna");
        var reset = await administration.ResetAsync(anna.Id, CancellationToken.None);
        var permissions = await administration.SetPermissionsAsync(anna.Id, UserPermissions.View, CancellationToken.None);
        var disabled = await administration.SetDisabledAsync(anna.Id, true, CancellationToken.None);
        var signIn = await accounts.SignInAsync("anna", reset.Passphrase, CancellationToken.None);
        var deleted = await administration.DeleteAsync(anna.Id, CancellationToken.None);

        Assert.True(created.Succeeded);
        Assert.Equal(24, created.Passphrase!.Length);
        Assert.True(reset.Succeeded);
        Assert.NotEqual(created.Passphrase, reset.Passphrase);
        Assert.True(permissions.Succeeded);
        Assert.True(disabled.Succeeded);
        Assert.False(signIn.Succeeded);
        Assert.True(deleted.Succeeded);
        Assert.Empty(await administration.ListAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad name")]
    [InlineData("anna")]
    public async Task ABadOrRepeatedNameIsRefused(string name)
    {
        var factory = Create();
        var administration = AdministrationFor(factory, Admin);
        await administration.CreateAsync("anna", UserPermissions.View, CancellationToken.None);

        var result = await administration.CreateAsync(name, UserPermissions.View, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task ANewUserNeedsAPermission()
    {
        var administration = AdministrationFor(Create(), Admin);

        var result = await administration.CreateAsync("anna", UserPermissions.None, CancellationToken.None);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task TheLastEnabledAdministratorCannotBeRemovedDisabledOrDemoted()
    {
        var factory = Create();
        var administration = AdministrationFor(factory, Admin);
        await administration.CreateAsync("boss", UserPermissions.View | UserPermissions.Admin, CancellationToken.None);
        var boss = (await administration.ListAsync(CancellationToken.None)).Single();

        var delete = await administration.DeleteAsync(boss.Id, CancellationToken.None);
        var disable = await administration.SetDisabledAsync(boss.Id, true, CancellationToken.None);
        var demote = await administration.SetPermissionsAsync(boss.Id, UserPermissions.View, CancellationToken.None);

        Assert.False(delete.Succeeded);
        Assert.False(disable.Succeeded);
        Assert.False(demote.Succeeded);
        Assert.Single(await administration.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AnAdministratorCanGoWhenAnotherOneIsLeft()
    {
        var factory = Create();
        var administration = AdministrationFor(factory, Admin);
        await administration.CreateAsync("boss", UserPermissions.View | UserPermissions.Admin, CancellationToken.None);
        await administration.CreateAsync("deputy", UserPermissions.View | UserPermissions.Admin, CancellationToken.None);
        var boss = (await administration.ListAsync(CancellationToken.None)).Single(user => user.Name == "boss");

        var demote = await administration.SetPermissionsAsync(boss.Id, UserPermissions.View, CancellationToken.None);
        var deputy = (await administration.ListAsync(CancellationToken.None)).Single(user => user.Name == "deputy");
        var lastOne = await administration.DeleteAsync(deputy.Id, CancellationToken.None);

        Assert.True(demote.Succeeded);
        Assert.False(lastOne.Succeeded);
    }

    [Fact]
    public async Task WithoutLocalSignInThePageIsNotAvailable()
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Watcher:Path", Path.Combine(_folder, "inbox"));
            builder.UseSetting("Queue:DatabasePath", Path.Combine(_folder, "queue.db"));
        });
        _factories.Add(factory);
        var administration = AdministrationFor(factory, Admin);

        var result = await administration.CreateAsync("anna", UserPermissions.View, CancellationToken.None);

        Assert.False(administration.Available);
        Assert.False(result.Succeeded);
    }

    private static UsersModel ModelFor(WebApplicationFactory<Program> factory, params string[] permissions) =>
        new(AdministrationFor(factory, permissions), new UiText(new FakeNavigation()));

    [Fact]
    public async Task ThePageModelCreatesAUserAndShowsThePassphraseOnce()
    {
        var model = ModelFor(Create(), Admin);
        await model.LoadAsync(CancellationToken.None);
        model.Name = "anna";
        model.ToggleNew(UserPermissions.Admin, on: true);
        model.ToggleNew(UserPermissions.Add, on: false);

        await model.CreateAsync(CancellationToken.None);

        Assert.True(model.Available);
        Assert.Null(model.Error);
        Assert.True(model.SecretIsNew);
        Assert.Equal("anna", model.Secret!.Name);
        Assert.Equal(string.Empty, model.Name);
        var anna = Assert.Single(model.Users);
        Assert.Equal(UserPermissions.View | UserPermissions.Manage | UserPermissions.Admin, anna.Permissions);
        Assert.Equal("active", model.StateLabel(anna));
        Assert.Equal("ok", UsersModel.StateClass(anna));
        Assert.Equal("never", model.LastLogin(anna));
    }

    [Fact]
    public async Task ThePageModelShowsTheErrorAndKeepsWhatWasTyped()
    {
        var model = ModelFor(Create(), Admin);
        model.Name = "bad name";

        await model.CreateAsync(CancellationToken.None);

        Assert.NotNull(model.Error);
        Assert.Null(model.Secret);
        Assert.Equal("bad name", model.Name);
    }

    [Fact]
    public async Task ThePageModelResetsDisablesChangesAndDeletes()
    {
        var model = ModelFor(Create(), Admin);
        model.Name = "boss";
        model.ToggleNew(UserPermissions.Admin, on: true);
        await model.CreateAsync(CancellationToken.None);
        model.Name = "anna";
        model.ToggleNew(UserPermissions.Admin, on: false);
        await model.CreateAsync(CancellationToken.None);
        var anna = model.Users.Single(user => user.Name == "anna");

        await model.ResetAsync(anna, CancellationToken.None);
        var reset = model.Secret;
        await model.TogglePermissionAsync(anna, UserPermissions.Add, on: false, CancellationToken.None);
        var afterPermission = model.Secret;
        anna = model.Users.Single(user => user.Name == "anna");
        await model.ToggleDisabledAsync(anna, CancellationToken.None);
        anna = model.Users.Single(user => user.Name == "anna");
        var disabledLabel = model.StateLabel(anna);
        var disabledClass = UsersModel.StateClass(anna);
        model.ConfirmDelete = anna.Id;
        await model.DeleteAsync(anna, CancellationToken.None);

        Assert.False(model.SecretIsNew);
        Assert.NotNull(reset!.Passphrase);
        Assert.Same(reset, afterPermission);
        Assert.Equal("disabled", disabledLabel);
        Assert.Equal("muted", disabledClass);
        Assert.Null(model.ConfirmDelete);
        Assert.Equal(["boss"], model.Users.Select(user => user.Name));
    }

    [Fact]
    public async Task ThePageModelReportsTheLastAdministrator()
    {
        var model = ModelFor(Create(), Admin);
        model.Name = "boss";
        model.ToggleNew(UserPermissions.Admin, on: true);
        await model.CreateAsync(CancellationToken.None);
        var boss = model.Users.Single();

        await model.DeleteAsync(boss, CancellationToken.None);

        Assert.Contains("administrator", model.Error, StringComparison.Ordinal);
        Assert.Single(model.Users);
    }

    [Fact]
    public void ALockedUserIsShownAsLocked()
    {
        var model = ModelFor(Create(), Admin);
        var locked = new LocalUser(Guid.NewGuid(), "x", "h", UserPermissions.View, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0, DateTimeOffset.UtcNow.AddMinutes(5), false);

        Assert.Equal("locked", model.StateLabel(locked));
        Assert.Equal("bad", UsersModel.StateClass(locked));
        Assert.NotEqual("never", model.LastLogin(locked));
    }

    [Fact]
    public async Task ChangesToAUserThatDoesNotExistOrWithoutAnyPermissionAreRefused()
    {
        var factory = Create();
        var administration = AdministrationFor(factory, Admin);
        var anyone = Guid.NewGuid();
        await administration.CreateAsync("anna", UserPermissions.View, CancellationToken.None);
        var anna = (await administration.ListAsync(CancellationToken.None)).Single();

        var results = new[]
        {
            await administration.ResetAsync(anyone, CancellationToken.None),
            await administration.SetPermissionsAsync(anyone, UserPermissions.View, CancellationToken.None),
            await administration.SetDisabledAsync(anyone, true, CancellationToken.None),
            await administration.DeleteAsync(anyone, CancellationToken.None),
            await administration.SetPermissionsAsync(anna.Id, UserPermissions.None, CancellationToken.None),
        };

        Assert.All(results, result => Assert.False(result.Succeeded));
        Assert.All(results, result => Assert.NotNull(result.Error));
    }

    [Fact]
    public async Task AViewerCannotResetChangeDisableOrDelete()
    {
        var factory = Create();
        var administrator = AdministrationFor(factory, Admin);
        await administrator.CreateAsync("anna", UserPermissions.View, CancellationToken.None);
        var anna = (await administrator.ListAsync(CancellationToken.None)).Single();
        var viewer = AdministrationFor(factory, "printserver.view");

        var results = new[]
        {
            await viewer.ResetAsync(anna.Id, CancellationToken.None),
            await viewer.SetPermissionsAsync(anna.Id, UserPermissions.Admin, CancellationToken.None),
            await viewer.SetDisabledAsync(anna.Id, true, CancellationToken.None),
            await viewer.DeleteAsync(anna.Id, CancellationToken.None),
        };

        Assert.All(results, result => Assert.False(result.Succeeded));
        Assert.Single(await administrator.ListAsync(CancellationToken.None));
    }

    private WebApplicationFactory<Program> CreateWithIdentity(bool localLogin)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("WebUi:Authority", "http://idp.test");
            builder.UseSetting("WebUi:ClientId", "printserver-client");
            builder.UseSetting("WebUi:ClientSecret", "secret");
            builder.UseSetting("WebUi:RequireHttpsMetadata", "false");
            builder.UseSetting("WebUi:LocalLogin", localLogin ? "true" : "false");
            builder.UseSetting("Watcher:Path", Path.Combine(_folder, "inbox"));
            builder.UseSetting("Queue:DatabasePath", Path.Combine(_folder, "queue.db"));
        });
        _factories.Add(factory);
        return factory;
    }

    private static async Task<ExternalUser> SeenAsync(WebApplicationFactory<Program> factory, string subject, string name, UserPermissions fromToken)
    {
        var store = factory.Services.GetRequiredService<IExternalUserStore>();
        return await store.RecordSignInAsync("http://idp.test", subject, name, fromToken, DateTimeOffset.UtcNow, CancellationToken.None);
    }

    [Fact]
    public async Task AnAdministratorManagesTheUsersOfIdentityFromPrintServer()
    {
        var factory = CreateWithIdentity(localLogin: false);
        var administration = AdministrationFor(factory, Admin);
        var mario = await SeenAsync(factory, "u1", "Mario", UserPermissions.View);
        await SeenAsync(factory, "u2", "Anna", UserPermissions.View | UserPermissions.Admin);

        var added = await administration.SetExternalPermissionsAsync(mario.Id, UserPermissions.Add, CancellationToken.None);
        var blocked = await administration.SetExternalDisabledAsync(mario.Id, true, CancellationToken.None);
        var listed = await administration.ListExternalAsync(CancellationToken.None);
        var forgotten = await administration.ForgetExternalAsync(mario.Id, CancellationToken.None);

        Assert.False(administration.LocalAvailable);
        Assert.True(administration.ExternalAvailable);
        Assert.True(administration.Available);
        Assert.True(added.Succeeded);
        Assert.True(blocked.Succeeded);
        Assert.Equal(UserPermissions.Add, listed.Single(user => user.Name == "Mario").ExtraPermissions);
        Assert.True(listed.Single(user => user.Name == "Mario").Disabled);
        Assert.True(forgotten.Succeeded);
        Assert.Equal(["Anna"], (await administration.ListExternalAsync(CancellationToken.None)).Select(user => user.Name));
    }

    [Fact]
    public async Task OnlyAnAdministratorCanChangeTheUsersOfIdentity()
    {
        var factory = CreateWithIdentity(localLogin: false);
        var mario = await SeenAsync(factory, "u1", "Mario", UserPermissions.View);
        var viewer = AdministrationFor(factory, "printserver.view");

        var results = new[]
        {
            await viewer.SetExternalPermissionsAsync(mario.Id, UserPermissions.Admin, CancellationToken.None),
            await viewer.SetExternalDisabledAsync(mario.Id, true, CancellationToken.None),
            await viewer.ForgetExternalAsync(mario.Id, CancellationToken.None),
        };

        Assert.All(results, result => Assert.False(result.Succeeded));
        Assert.Empty(await viewer.ListExternalAsync(CancellationToken.None));
        Assert.Single(await factory.Services.GetRequiredService<IExternalUserStore>().ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ThePagesOfIdentityAreNotThereWithoutIdentityOrForAnUnknownUser()
    {
        var local = AdministrationFor(Create(), Admin);
        var factory = CreateWithIdentity(localLogin: false);
        var administration = AdministrationFor(factory, Admin);

        var withoutIdentity = await local.SetExternalDisabledAsync(Guid.NewGuid(), true, CancellationToken.None);
        var results = new[]
        {
            await administration.SetExternalPermissionsAsync(Guid.NewGuid(), UserPermissions.Admin, CancellationToken.None),
            await administration.SetExternalDisabledAsync(Guid.NewGuid(), true, CancellationToken.None),
            await administration.ForgetExternalAsync(Guid.NewGuid(), CancellationToken.None),
        };

        Assert.False(local.ExternalAvailable);
        Assert.False(withoutIdentity.Succeeded);
        Assert.All(results, result => Assert.False(result.Succeeded));
    }

    [Fact]
    public async Task AdministratorsOfIdentityCountWhenAskingIfAnAdministratorIsLeft()
    {
        var factory = CreateWithIdentity(localLogin: true);
        var administration = AdministrationFor(factory, Admin);
        await administration.CreateAsync("boss", UserPermissions.View | UserPermissions.Admin, CancellationToken.None);
        var boss = (await administration.ListAsync(CancellationToken.None)).Single();
        var external = await SeenAsync(factory, "u1", "Anna", UserPermissions.View);
        await administration.SetExternalPermissionsAsync(external.Id, UserPermissions.Admin, CancellationToken.None);

        var deleted = await administration.DeleteAsync(boss.Id, CancellationToken.None);
        var demoted = await administration.SetExternalPermissionsAsync(external.Id, UserPermissions.None, CancellationToken.None);
        var blocked = await administration.SetExternalDisabledAsync(external.Id, true, CancellationToken.None);
        var forgotten = await administration.ForgetExternalAsync(external.Id, CancellationToken.None);

        Assert.True(deleted.Succeeded);
        Assert.False(demoted.Succeeded);
        Assert.False(blocked.Succeeded);
        Assert.False(forgotten.Succeeded);
        Assert.Single(await administration.ListExternalAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AnAdministratorOfTheTokenIsNotLostByTakingAwayWhatWasAddedHere()
    {
        var factory = CreateWithIdentity(localLogin: true);
        var administration = AdministrationFor(factory, Admin);
        var external = await SeenAsync(factory, "u1", "Anna", UserPermissions.View | UserPermissions.Admin);
        await administration.SetExternalPermissionsAsync(external.Id, UserPermissions.Admin, CancellationToken.None);

        var result = await administration.SetExternalPermissionsAsync(external.Id, UserPermissions.None, CancellationToken.None);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task APageModelShowsAndChangesTheUsersOfIdentity()
    {
        var factory = CreateWithIdentity(localLogin: true);
        var model = ModelFor(factory, Admin);
        model.Name = "boss";
        model.ToggleNew(UserPermissions.Admin, on: true);
        await model.CreateAsync(CancellationToken.None);
        var seen = await SeenAsync(factory, "u1", "Mario", UserPermissions.View);
        await model.LoadAsync(CancellationToken.None);
        var mario = Assert.Single(model.ExternalUsers);

        await model.ToggleExternalPermissionAsync(mario, UserPermissions.Manage, on: true, CancellationToken.None);
        mario = Assert.Single(model.ExternalUsers);
        await model.ToggleExternalDisabledAsync(mario, CancellationToken.None);
        mario = Assert.Single(model.ExternalUsers);
        var label = model.StateLabel(mario);
        var stateClass = UsersModel.StateClass(mario);
        var fromIdentity = UsersModel.FromIdentity(mario);
        var lastSeen = model.LastSeen(mario);
        model.ConfirmForget = mario.Id;
        await model.ForgetExternalAsync(mario, CancellationToken.None);

        Assert.True(model.LocalAvailable);
        Assert.True(model.ExternalAvailable);
        Assert.Equal(seen.Id, mario.Id);
        Assert.Equal(UserPermissions.Manage, mario.ExtraPermissions);
        Assert.Equal("disabled", label);
        Assert.Equal("muted", stateClass);
        Assert.Equal("view", fromIdentity);
        Assert.NotEmpty(lastSeen);
        Assert.Null(model.ConfirmForget);
        Assert.Empty(model.ExternalUsers);
        Assert.Equal("-", UsersModel.FromIdentity(seen with { TokenPermissions = UserPermissions.None }));
    }
}
