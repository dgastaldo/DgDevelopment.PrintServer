using System.Net;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PrintServer.Core.Accounts;

namespace PrintServer.UnitTests.WebUi;

public sealed class IdentityUsersWebTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"printserver-idusers-{Guid.NewGuid():N}");
    private readonly FakeIdentityProvider _idp = new();
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public IdentityUsersWebTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "inbox"));
        _idp.StartAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }

        _idp.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class RemoteAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
                return pipeline(context);
            });
            next(app);
        };
    }

    private WebApplicationFactory<Program> Create()
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("WebUi:Authority", FakeIdentityProvider.Issuer);
            builder.UseSetting("WebUi:ClientId", FakeIdentityProvider.ClientId);
            builder.UseSetting("WebUi:ClientSecret", FakeIdentityProvider.ClientSecret);
            builder.UseSetting("WebUi:RequireHttpsMetadata", "false");
            builder.UseSetting("WebUi:AllowedNetworks:0", "0.0.0.0/0");
            builder.UseSetting("Watcher:Path", Path.Combine(_folder, "inbox"));
            builder.UseSetting("Queue:DatabasePath", Path.Combine(_folder, "queue.db"));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new RemoteAddressFilter());
                services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
                {
                    options.Backchannel = _idp.Client;
                    options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                        FakeIdentityProvider.Issuer + "/.well-known/openid-configuration",
                        new OpenIdConnectConfigurationRetriever(),
                        new HttpDocumentRetriever(_idp.Client) { RequireHttps = false });
                });
            });
        });
        _factories.Add(factory);
        return factory;
    }

    private async Task<HttpResponseMessage> SignInAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(factory);

        var challenge = await client.GetAsync(new Uri("/", UriKind.Relative));
        var authorize = await _idp.Client.GetAsync(challenge.Headers.Location);
        return await client.GetAsync(new Uri(authorize.Headers.Location!.PathAndQuery, UriKind.Relative));
    }

    private static HttpClient ClientOf(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    [Fact]
    public async Task TheFirstSignInThroughIdentityRemembersTheUser()
    {
        _idp.Permissions = ["printserver.view"];
        var factory = Create();
        using var client = ClientOf(factory);

        var callback = await SignInAsync(factory, client);
        var users = await factory.Services.GetRequiredService<IExternalUserStore>().ListAsync(CancellationToken.None);

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var user = Assert.Single(users);
        Assert.Equal("Mario Rossi", user.Name);
        Assert.Equal(FakeIdentityProvider.Issuer, user.Issuer);
        Assert.Equal(UserPermissions.View, user.TokenPermissions);
    }

    [Fact]
    public async Task AUserBlockedInPrintServerGetsAMessageNotTheProviderAgain()
    {
        _idp.Permissions = ["printserver.view"];
        var factory = Create();
        using var first = ClientOf(factory);
        await SignInAsync(factory, first);
        var store = factory.Services.GetRequiredService<IExternalUserStore>();
        var user = Assert.Single(await store.ListAsync(CancellationToken.None));
        await store.SetDisabledAsync(user.Id, true, CancellationToken.None);
        using var second = ClientOf(factory);

        var callback = await SignInAsync(factory, second);
        var page = await second.GetAsync(new Uri("/jobs", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, callback.StatusCode);
        Assert.Contains("blocked in PrintServer", await callback.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
    }

    [Fact]
    public async Task PermissionsAddedHereCountAsIfTheTokenHadThem()
    {
        _idp.Permissions = ["printserver.view"];
        var factory = Create();
        using var plain = ClientOf(factory);
        await SignInAsync(factory, plain);
        var store = factory.Services.GetRequiredService<IExternalUserStore>();
        var user = Assert.Single(await store.ListAsync(CancellationToken.None));
        var before = await plain.GetAsync(new Uri("/users", UriKind.Relative));
        await store.SetExtraPermissionsAsync(user.Id, UserPermissions.Admin, CancellationToken.None);
        using var admin = ClientOf(factory);

        await SignInAsync(factory, admin);
        var after = await admin.GetAsync(new Uri("/users", UriKind.Relative));
        var body = await after.Content.ReadAsStringAsync();

        Assert.NotEqual(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Contains("Users of DgDevelopment Identity", body, StringComparison.Ordinal);
        Assert.Contains("Mario Rossi", body, StringComparison.Ordinal);
    }
}
