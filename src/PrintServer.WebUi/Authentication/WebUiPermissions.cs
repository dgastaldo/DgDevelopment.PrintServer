namespace PrintServer.WebUi.Authentication;

public static class WebUiPermissions
{
    public const string ClaimType = "printserver:permission";

    /// <summary>Which sign-in the user came through: <see cref="LocalProvider"/> or <see cref="IdentityProvider"/>.</summary>
    public const string ProviderClaimType = "printserver:provider";

    public const string LocalProvider = "local";

    public const string IdentityProvider = "identity";

    public const string AccessPolicy = "WebUi.Access";

    public const string ManagePolicy = "WebUi.Manage";

    public const string AddPolicy = "WebUi.Add";

    public const string FlipPolicy = "WebUi.Flip";

    public const string AdminPolicy = "WebUi.Admin";
}
