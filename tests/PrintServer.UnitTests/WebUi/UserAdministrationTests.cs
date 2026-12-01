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
}
