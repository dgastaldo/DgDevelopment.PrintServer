using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PrintServer.Core.Accounts;
using PrintServer.WebUi.Authentication;

namespace PrintServer.WebUi;

public static class WebUiServiceCollectionExtensions
{
    public const string LoginPath = "/login";

    public const string LogoutPath = "/logout";


    public static IServiceCollection AddWebUi(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new WebUiOptions();
        configuration.GetSection(WebUiOptions.SectionName).Bind(options);

        services.AddOptions<WebUiOptions>()
            .Bind(configuration.GetSection(WebUiOptions.SectionName))
            .Validate(IsValid, "WebUi options are invalid: Authority must be an absolute URL, SessionLifetime and RefreshInterval must be positive and the three permissions must differ from nothing.")
            .ValidateOnStart();

        if (!options.Enabled)
        {
            return services;
        }

        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddCascadingAuthenticationState();
        services.AddAuthorization(authorization => WebUiAuthorization.AddPolicies(authorization, options));
        services.AddScoped<UiText>();
        services.AddScoped<QueueView>();
        services.AddScoped<WebUiActions>();
        services.AddScoped<UserAdministration>();

        services.AddSingleton<NetworkAccess>();
        services.AddSingleton<HttpsCertificateMonitor>();
        services.AddSingleton<LoginThrottle>();

        var authentication = services.AddAuthentication(scheme =>
        {
            scheme.DefaultScheme = options.RequiresLogin ? CookieAuthenticationDefaults.AuthenticationScheme : LoopbackAuthenticationHandler.SchemeName;
            scheme.DefaultChallengeScheme = ChallengeScheme(options);
        });

        if (options.RequiresLogin)
        {
            var cookies = authentication
                .AddCookie(cookie =>
                {
                    cookie.ExpireTimeSpan = options.SessionLifetime;
                    cookie.SlidingExpiration = false;
                    cookie.Cookie.HttpOnly = true;
                    cookie.Cookie.SameSite = SameSiteMode.Lax;
                    cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    cookie.Cookie.Name = "printserver.session";
                    cookie.LoginPath = LoginPath;
                    cookie.Events.OnRedirectToLogin = context =>
                    {
                        var language = UiLanguage.FromPath(context.Request.Path.Value ?? "/");
                        var target = UiLanguage.Link(language, LoginPath) + "?returnUrl=" + Uri.EscapeDataString(SafeReturnUrl(context.Request.Path + context.Request.QueryString));
                        context.Response.Redirect(target);
                        return Task.CompletedTask;
                    };
                    cookie.Events.OnRedirectToAccessDenied = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    };
                });
            if (options.IsOidcConfigured)
            {
                cookies.AddOpenIdConnect(oidc => ConfigureOpenIdConnect(oidc, options));
            }
        }
        else
        {
            authentication.AddScheme<AuthenticationSchemeOptions, LoopbackAuthenticationHandler>(LoopbackAuthenticationHandler.SchemeName, _ => { });
        }

        return services;
    }

    public static IEndpointRouteBuilder MapWebUi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = app.Services.GetRequiredService<IOptions<WebUiOptions>>().Value;
        if (!options.Enabled)
        {
            return app;
        }

        if (options.LocalLogin && app.Services.GetService<PrintServer.Queue.Accounts.LocalAccounts>() is null)
        {
            throw new InvalidOperationException("WebUi:LocalLogin needs the queue: set Watcher:Path.");
        }

        var network = app.Services.GetRequiredService<NetworkAccess>();
        app.Use(async (context, next) =>
        {
            if (!network.IsAllowed(context.Connection.RemoteIpAddress))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context).ConfigureAwait(false);
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        if (options.LocalLogin)
        {
            LocalLoginEndpoints.Map(app, options);
        }
        else if (options.IsOidcConfigured)
        {
            app.MapGet(LoginPath, (string? returnUrl) => Results.Challenge(
                new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) },
                [OpenIdConnectDefaults.AuthenticationScheme]));
            app.MapGet(LogoutPath, () => Results.SignOut(
                new AuthenticationProperties { RedirectUri = "/" },
                [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]));
        }

        app.MapStaticAssets();
        app.MapRazorComponents<Components.App>()
            .AddInteractiveServerRenderMode()
            .RequireAuthorization(WebUiPermissions.AccessPolicy);
        return app;
    }

    private static string ChallengeScheme(WebUiOptions options)
    {
        if (!options.RequiresLogin)
        {
            return LoopbackAuthenticationHandler.SchemeName;
        }

        return options.LocalLogin ? CookieAuthenticationDefaults.AuthenticationScheme : OpenIdConnectDefaults.AuthenticationScheme;
    }

    private const string BlockedReason = "printserver:blocked";

    internal static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl[0] == '/' && (returnUrl.Length == 1 || (returnUrl[1] != '/' && returnUrl[1] != '\\'))
            ? returnUrl
            : "/";

    private static bool IsValid(WebUiOptions options) =>
        options.SessionLifetime > TimeSpan.Zero
        && options.RefreshInterval > TimeSpan.Zero
        && !string.IsNullOrWhiteSpace(options.PermissionClaim)
        && !string.IsNullOrWhiteSpace(options.ViewPermission)
        && !string.IsNullOrWhiteSpace(options.ManagePermission)
        && !string.IsNullOrWhiteSpace(options.AddPermission)
        && (string.IsNullOrWhiteSpace(options.Authority) || Uri.TryCreate(options.Authority, UriKind.Absolute, out _));

    private static void ConfigureOpenIdConnect(OpenIdConnectOptions oidc, WebUiOptions options)
    {
        oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        oidc.Authority = options.Authority;
        oidc.ClientId = options.ClientId;
        oidc.ClientSecret = options.ClientSecret;
        oidc.RequireHttpsMetadata = options.RequireHttpsMetadata;
        oidc.ResponseType = "code";
        oidc.ResponseMode = OpenIdConnectResponseMode.Query;
        oidc.CorrelationCookie.SameSite = SameSiteMode.Lax;
        oidc.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        oidc.NonceCookie.SameSite = SameSiteMode.Lax;
        oidc.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        oidc.UsePkce = true;
        oidc.SaveTokens = false;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.MapInboundClaims = false;
        oidc.Scope.Clear();
        oidc.Scope.Add("openid");
        oidc.Scope.Add("profile");
        oidc.Scope.Add("email");
        oidc.TokenValidationParameters.NameClaimType = "name";
        oidc.Events = new OpenIdConnectEvents
        {
            OnTokenValidated = async context =>
            {
                var permissions = AccessTokenPermissions.Read(context.TokenEndpointResponse?.AccessToken, options.PermissionClaim);
                if (context.Principal?.Identity is ClaimsIdentity identity
                    && !await IdentityUsers.ApplyAsync(
                        identity,
                        permissions,
                        options,
                        context.HttpContext.RequestServices.GetService<IExternalUserStore>(),
                        context.HttpContext.RequestServices.GetRequiredService<TimeProvider>(),
                        context.HttpContext.RequestAborted).ConfigureAwait(false))
                {
                    context.Fail(BlockedReason);
                }
            },
            OnRemoteFailure = async context =>
            {
                if (!string.Equals(context.Failure?.Message, BlockedReason, StringComparison.Ordinal))
                {
                    return;
                }

                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync(
                    "This user is blocked in PrintServer. / Questo utente \u00e8 bloccato in PrintServer.",
                    context.HttpContext.RequestAborted).ConfigureAwait(false);
            },
        };
    }
}
