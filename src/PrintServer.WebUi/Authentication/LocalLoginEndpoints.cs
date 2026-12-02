using System.Globalization;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Queue.Accounts;

namespace PrintServer.WebUi.Authentication;

internal static class LocalLoginEndpoints
{
    public const string OidcLoginPath = "/login/oidc";

    public static void Map(IEndpointRouteBuilder app, WebUiOptions options)
    {
        foreach (var language in UiLanguage.Supported)
        {
            var path = UiLanguage.Link(language, WebUiServiceCollectionExtensions.LoginPath);
            app.MapGet(path, (HttpContext context, IAntiforgery antiforgery, string? returnUrl, string? error) =>
                Results.Content(Page(language, options, SafeReturn(returnUrl), error, antiforgery.GetAndStoreTokens(context)), "text/html; charset=utf-8"))
                .AllowAnonymous();
            app.MapPost(path, (HttpContext context, IFormCollection form, LocalAccounts accounts, LoginThrottle throttle, TimeProvider time) =>
                SignInAsync(context, form, accounts, throttle, time, options, language))
                .AllowAnonymous();
        }

        app.MapGet(WebUiServiceCollectionExtensions.LogoutPath, () => Results.SignOut(
            new AuthenticationProperties { RedirectUri = "/" },
            options.IsOidcConfigured
                ? [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]
                : [CookieAuthenticationDefaults.AuthenticationScheme]));

        if (options.IsOidcConfigured)
        {
            app.MapGet(OidcLoginPath, (string? returnUrl) => Results.Challenge(
                new AuthenticationProperties { RedirectUri = SafeReturn(returnUrl) },
                [OpenIdConnectDefaults.AuthenticationScheme]))
                .AllowAnonymous();
        }
    }

    internal static ClaimsPrincipal CreatePrincipal(LocalUser user, WebUiOptions options)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, user.Name) };
        AddPermission(claims, user.Permissions, UserPermissions.View, options.ViewPermission);
        AddPermission(claims, user.Permissions, UserPermissions.Manage, options.ManagePermission);
        AddPermission(claims, user.Permissions, UserPermissions.Add, options.AddPermission);
        AddPermission(claims, user.Permissions, UserPermissions.Admin, options.AdminPermission);
        claims.Add(new Claim(WebUiPermissions.ProviderClaimType, WebUiPermissions.LocalProvider));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Local"));
    }

    private static void AddPermission(List<Claim> claims, UserPermissions have, UserPermissions flag, string value)
    {
        if (have.HasFlag(flag))
        {
            claims.Add(new Claim(WebUiPermissions.ClaimType, value));
        }
    }

    private static async Task<IResult> SignInAsync(
        HttpContext context,
        IFormCollection form,
        LocalAccounts accounts,
        LoginThrottle throttle,
        TimeProvider time,
        WebUiOptions options,
        string language)
    {
        var returnUrl = SafeReturn(form["returnUrl"]);
        var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (throttle.IsBlocked(key))
        {
            return Failure(language, returnUrl, "locked");
        }

        var result = await accounts.SignInAsync(form["name"], form["passphrase"], context.RequestAborted).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throttle.RecordFailure(key);
            return Failure(language, returnUrl, result.Outcome == SignInOutcome.LockedOut ? "locked" : "failed");
        }

        throttle.Reset(key);
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            CreatePrincipal(result.User!, options),
            new AuthenticationProperties { IsPersistent = false, ExpiresUtc = time.GetUtcNow() + options.SessionLifetime })
            .ConfigureAwait(false);
        return Results.Redirect(returnUrl);
    }

    private static IResult Failure(string language, string returnUrl, string error) =>
        Results.Redirect($"{UiLanguage.Link(language, WebUiServiceCollectionExtensions.LoginPath)}?error={error}&returnUrl={Uri.EscapeDataString(returnUrl)}");

    private static string SafeReturn(string? returnUrl) => WebUiServiceCollectionExtensions.SafeReturnUrl(returnUrl);

    private static string Text(string language, string key) =>
        Strings.Manager.GetString(key, CultureInfo.GetCultureInfo(language)) ?? key;

    private static string Page(string language, WebUiOptions options, string returnUrl, string? error, AntiforgeryTokenSet tokens)
    {
        static string Encode(string value) => WebUtility.HtmlEncode(value);
        var message = error switch
        {
            "failed" => Text(language, "Login.Failed"),
            "locked" => Text(language, "Login.Locked"),
            _ => null,
        };
        var other = language == UiLanguage.Default ? "it" : UiLanguage.Default;
        var otherPath = UiLanguage.Link(other, WebUiServiceCollectionExtensions.LoginPath) + "?returnUrl=" + Uri.EscapeDataString(returnUrl);
        var oidc = options.IsOidcConfigured
            ? $"<p><a href=\"{OidcLoginPath}?returnUrl={Uri.EscapeDataString(returnUrl)}\">{Encode(Text(language, "Login.Oidc"))}</a></p>"
            : string.Empty;
        var banner = message is null ? string.Empty : $"<p class=\"banner bad\">{Encode(message)}</p>";

        return $$"""
            <!DOCTYPE html>
            <html lang="{{language}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{Encode(Text(language, "Login.Title"))}} - PrintServer</title>
            <style>{{Styles.Css}} form.login { display:flex; flex-direction:column; gap:.75rem; max-width:420px; } form.login input { font:inherit; padding:.4rem .5rem; border:1px solid var(--line); border-radius:6px; background:var(--bg); color:var(--fg); }</style>
            </head>
            <body>
            <header class="top"><span class="brand">PrintServer</span><span class="lang"><a href="{{Encode(otherPath)}}" lang="{{other}}">{{other.ToUpperInvariant()}}</a></span></header>
            <main class="page">
            <h1>{{Encode(Text(language, "Login.Title"))}}</h1>
            {{banner}}
            <form class="login" method="post" action="{{UiLanguage.Link(language, WebUiServiceCollectionExtensions.LoginPath)}}">
            <input type="hidden" name="{{Encode(tokens.FormFieldName)}}" value="{{Encode(tokens.RequestToken ?? string.Empty)}}">
            <input type="hidden" name="returnUrl" value="{{Encode(returnUrl)}}">
            <label>{{Encode(Text(language, "Login.Name"))}}<input name="name" autocomplete="username" autocapitalize="none" required autofocus></label>
            <label>{{Encode(Text(language, "Login.Passphrase"))}}<input name="passphrase" type="password" autocomplete="current-password" autocapitalize="none" spellcheck="false" required></label>
            <p class="note">{{Encode(Text(language, "Login.Hint"))}}</p>
            <button type="submit">{{Encode(Text(language, "Login.Submit"))}}</button>
            </form>
            {{oidc}}
            </main>
            </body>
            </html>
            """;
    }
}
