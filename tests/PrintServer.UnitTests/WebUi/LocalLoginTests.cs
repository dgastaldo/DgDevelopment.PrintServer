using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PrintServer.Core.Accounts;
using PrintServer.Queue.Accounts;

namespace PrintServer.UnitTests.WebUi;

public sealed partial class LocalLoginTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"printserver-login-{Guid.NewGuid():N}");
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public LocalLoginTests() => Directory.CreateDirectory(Path.Combine(_folder, "inbox"));

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class RemoteAddressFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                context.Connection.RemoteIpAddress ??= address;

                return pipeline(context);
            });
            next(app);
        };
    }

    private (HttpClient Client, LocalAccounts Accounts) Create(string remote = "10.0.0.5", params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("WebUi:LocalLogin", "true");
            builder.UseSetting("Watcher:Path", Path.Combine(_folder, "inbox"));
            builder.UseSetting("Queue:DatabasePath", Path.Combine(_folder, "queue.db"));
            builder.UseSetting("WebUi:AllowedNetworks:0", "0.0.0.0/0");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(IPAddress.Parse(remote))));
        });
        _factories.Add(factory);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        return (client, factory.Services.GetRequiredService<LocalAccounts>());
    }

    [GeneratedRegex("name=\"(?<name>[^\"]+)\" value=\"(?<value>[^\"]+)\"")]
    private static partial Regex HiddenField();

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string name, string? passphrase, string path = "/login", string returnUrl = "/")
    {
        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative));
        var token = HiddenField().Match(page);
        Assert.True(token.Success);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [token.Groups["name"].Value] = System.Net.WebUtility.HtmlDecode(token.Groups["value"].Value),
            ["returnUrl"] = returnUrl,
            ["name"] = name,
            ["passphrase"] = passphrase ?? string.Empty,
        });
        return await client.PostAsync(new Uri(path, UriKind.Relative), form);
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) => client.GetAsync(new Uri(path, UriKind.Relative));

    private static async Task<string> NewUserAsync(LocalAccounts accounts, string name, UserPermissions permissions)
    {
        var created = await accounts.CreateAsync(name, permissions, CancellationToken.None);
        return created!.Passphrase;
    }

    [Fact]
    public async Task AnAnonymousVisitorIsSentToTheLoginPage()
    {
        var (client, _) = Create();

        var response = await GetAsync(client, "/jobs");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login?returnUrl=%2Fjobs", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task TheLoginPageAndTheRedirectFollowTheLanguageOfTheAddress()
    {
        var (client, _) = Create();

        var redirect = await GetAsync(client, "/it/jobs");
        var italian = await client.GetStringAsync(new Uri("/it/login", UriKind.Relative));
        var english = await client.GetStringAsync(new Uri("/login", UriKind.Relative));

        Assert.Equal("/it/login?returnUrl=%2Fit%2Fjobs", redirect.Headers.Location!.OriginalString);
        Assert.Contains("Nome utente", italian, StringComparison.Ordinal);
        Assert.Contains("alfabeto NATO", italian, StringComparison.Ordinal);
        Assert.Contains("User name", english, StringComparison.Ordinal);
        Assert.Contains("NATO alphabet", english, StringComparison.Ordinal);
        Assert.Contains("type=\"password\"", english, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APassphraseWithTheCharactersSignsTheUserIn()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);

        var response = await PostLoginAsync(client, "daniele", Passphrase.Format(passphrase));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
        Assert.Contains("printserver.session", string.Join(';', response.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);
        var page = await GetAsync(client, "/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("daniele", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTwentyFourWordsOfTheNatoAlphabetDoTheSame()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);

        var response = await PostLoginAsync(client, "daniele", NatoAlphabet.Spell(passphrase));

        Assert.Equal("/", response.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/")).StatusCode);
    }

    [Fact]
    public async Task TheVisitorGoesBackToThePageHeAskedFor()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);

        var response = await PostLoginAsync(client, "daniele", passphrase, returnUrl: "/jobs");

        Assert.Equal("/jobs", response.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    public async Task AnAddressOutsideThePageIsNotFollowed(string target)
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);

        var response = await PostLoginAsync(client, "daniele", passphrase, returnUrl: target);

        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task AWrongPassphraseShowsAnErrorAndDoesNotSignIn()
    {
        var (client, accounts) = Create();
        await NewUserAsync(accounts, "daniele", UserPermissions.View);

        var response = await PostLoginAsync(client, "daniele", Passphrase.Generate());

        Assert.StartsWith("/login?error=failed", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var page = await client.GetStringAsync(response.Headers.Location);
        Assert.Contains("Wrong user name or passphrase", page, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await GetAsync(client, "/")).StatusCode);
    }

    [Fact]
    public async Task TheItalianPageShowsTheErrorInItalian()
    {
        var (client, accounts) = Create();
        await NewUserAsync(accounts, "daniele", UserPermissions.View);

        var response = await PostLoginAsync(client, "daniele", Passphrase.Generate(), path: "/it/login");

        Assert.StartsWith("/it/login?error=failed", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Contains("errati", await client.GetStringAsync(response.Headers.Location), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TooManyWrongAttemptsLockTheUserEvenWithTheRightPassphrase()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);
        HttpResponseMessage last = new();
        for (var attempt = 0; attempt < LocalAccounts.MaxFailures; attempt++)
        {
            last = await PostLoginAsync(client, "daniele", Passphrase.Generate());
        }

        Assert.StartsWith("/login?error=locked", last.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var locked = await PostLoginAsync(client, "daniele", passphrase);
        Assert.StartsWith("/login?error=locked", locked.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Contains("Too many attempts", await client.GetStringAsync(locked.Headers.Location), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APostWithoutTheAntiforgeryTokenIsRefused()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "daniele", ["passphrase"] = passphrase });

        var response = await client.PostAsync(new Uri("/login", UriKind.Relative), form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await GetAsync(client, "/")).StatusCode);
    }

    [Fact]
    public async Task AUserWhoOnlyViewsCannotOpenTheAddPage()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "viewer", UserPermissions.View);
        await PostLoginAsync(client, "viewer", passphrase);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/add")).StatusCode);
    }

    [Fact]
    public async Task AUserWhoMayAddOpensTheAddPage()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "uploader", UserPermissions.View | UserPermissions.Add);
        await PostLoginAsync(client, "uploader", passphrase);

        var page = await GetAsync(client, "/add");

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("type=\"file\"", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SigningOutEndsTheSession()
    {
        var (client, accounts) = Create();
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);
        await PostLoginAsync(client, "daniele", passphrase);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/")).StatusCode);

        var logout = await GetAsync(client, "/logout");

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await GetAsync(client, "/")).StatusCode);
    }

    [Fact]
    public async Task AComputerOutsideTheAllowedNetworksIsRefusedEverywhere()
    {
        var (client, _) = Create("10.0.0.5", ("WebUi:AllowedNetworks:0", "192.168.50.0/24"));

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/login")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/health")).StatusCode);
    }

    [Fact]
    public async Task AComputerInsideTheAllowedNetworksReachesTheLoginPage()
    {
        var (client, _) = Create("192.168.50.9", ("WebUi:AllowedNetworks:0", "192.168.50.0/24"));

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/login")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/health")).StatusCode);
    }

    [Fact]
    public async Task AnAddressMappedToIpv6IsCheckedAsIpv4()
    {
        var (client, _) = Create("::ffff:192.168.50.9", ("WebUi:AllowedNetworks:0", "192.168.50.0/24"));

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/login")).StatusCode);
    }

    private static async Task<HttpStatusCode> LoginPageThroughTheProxyAsync(HttpClient client, string? forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("http://localhost/login"));
        request.Headers.Host = "printserver.example.test";
        request.Headers.Add("X-Forwarded-Proto", "https");
        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task BehindTheProxyTheNetworkIsCheckedOnTheAddressOfTheCaller()
    {
        var (client, _) = Create("127.0.0.1", ("ForwardedHeaders_Enabled", "true"), ("WebUi:AllowedNetworks:0", "192.168.50.0/24"));

        Assert.Equal(HttpStatusCode.OK, await LoginPageThroughTheProxyAsync(client, "192.168.50.9"));
        Assert.Equal(HttpStatusCode.Forbidden, await LoginPageThroughTheProxyAsync(client, "203.0.113.7"));
    }

    [Fact]
    public async Task ACallerCannotHideBehindTheProxyByAddingItsOwnForwardedAddress()
    {
        var (client, _) = Create("127.0.0.1", ("ForwardedHeaders_Enabled", "true"), ("WebUi:AllowedNetworks:0", "192.168.50.0/24"));

        Assert.Equal(HttpStatusCode.Forbidden, await LoginPageThroughTheProxyAsync(client, "192.168.50.9, 203.0.113.7"));
    }

    [Fact]
    public async Task BehindTheProxyTheSignInWorksAndTheCookieIsSecure()
    {
        var (client, accounts) = Create("127.0.0.1", ("ForwardedHeaders_Enabled", "true"), ("WebUi:AllowedNetworks:0", "192.168.50.0/24"));
        var passphrase = await NewUserAsync(accounts, "daniele", UserPermissions.View);
        using var page = new HttpRequestMessage(HttpMethod.Get, new Uri("http://localhost/login"));
        page.Headers.Add("X-Forwarded-For", "192.168.50.9");
        page.Headers.Add("X-Forwarded-Proto", "https");
        using var shown = await client.SendAsync(page);
        var token = HiddenField().Match(await shown.Content.ReadAsStringAsync());
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [token.Groups["name"].Value] = System.Net.WebUtility.HtmlDecode(token.Groups["value"].Value),
            ["returnUrl"] = "/",
            ["name"] = "daniele",
            ["passphrase"] = passphrase,
        });
        using var post = new HttpRequestMessage(HttpMethod.Post, new Uri("http://localhost/login")) { Content = form };
        post.Headers.Add("X-Forwarded-For", "192.168.50.9");
        post.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var cookie = string.Join(';', response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("printserver.session", cookie, StringComparison.Ordinal);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LocalLoginNeedsTheQueue()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("WebUi:LocalLogin", "true"));

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }
}
