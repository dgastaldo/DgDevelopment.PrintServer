using System.Security.Claims;
using PrintServer.Core.Accounts;

namespace PrintServer.WebUi.Authentication;

/// <summary>
/// What happens when a user comes back from the identity provider: the user is remembered, the permissions the administrator
/// granted here are added to the ones of the token, and a user the administrator blocked is turned away.
/// </summary>
internal static class IdentityUsers
{
    public static async Task<bool> ApplyAsync(
        ClaimsIdentity identity,
        IReadOnlyList<Claim> tokenPermissions,
        WebUiOptions options,
        IExternalUserStore? store,
        TimeProvider time,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(tokenPermissions);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);

        identity.AddClaims(tokenPermissions);
        identity.AddClaim(new Claim(WebUiPermissions.ProviderClaimType, WebUiPermissions.IdentityProvider));

        var issuer = identity.FindFirst("iss")?.Value;
        var subject = identity.FindFirst("sub")?.Value;
        if (store is null || string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
        {
            return true;
        }

        var name = string.IsNullOrWhiteSpace(identity.Name) ? subject : identity.Name;
        var fromToken = PermissionNames.FromValues(tokenPermissions.Select(claim => claim.Value), options);
        var user = await store.RecordSignInAsync(issuer, subject, name, fromToken, time.GetUtcNow(), ct).ConfigureAwait(false);
        if (user.Disabled)
        {
            return false;
        }

        var known = tokenPermissions.Select(claim => claim.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var value in PermissionNames.ToValues(user.ExtraPermissions, options).Where(value => known.Add(value)))
        {
            identity.AddClaim(new Claim(WebUiPermissions.ClaimType, value));
        }

        return true;
    }
}
