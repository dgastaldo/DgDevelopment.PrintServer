namespace PrintServer.WebUi;

public sealed class WebUiOptions
{
    public const string SectionName = "WebUi";

    public bool Enabled { get; set; } = true;

    public string? Authority { get; set; }

    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public bool RequireHttpsMetadata { get; set; } = true;

    public string PermissionClaim { get; set; } = "permissions";

    public string ViewPermission { get; set; } = "printserver.view";

    public string ManagePermission { get; set; } = "printserver.manage";

    public string AddPermission { get; set; } = "printserver.add";

    public string AdminPermission { get; set; } = "printserver.admin";

    /// <summary>Lets users sign in with a passphrase kept in the queue database.</summary>
    public bool LocalLogin { get; set; }

    /// <summary>Networks allowed to reach the page, in the form 192.168.1.0/24. Empty means the networks of this computer.</summary>
    public IList<string> AllowedNetworks { get; } = [];

    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Largest file the upload page accepts. Fixed on purpose: it is not configurable.</summary>
    public const long UploadSizeLimit = 25 * 1024 * 1024;

    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(3);

    public bool IsOidcConfigured => !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(ClientId);

    public bool RequiresLogin => IsOidcConfigured || LocalLogin;
}
