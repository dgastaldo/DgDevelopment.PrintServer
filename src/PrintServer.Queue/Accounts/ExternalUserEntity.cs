using PrintServer.Core.Accounts;

namespace PrintServer.Queue.Accounts;

public sealed class ExternalUserEntity
{
    public Guid Id { get; set; }

    public string Issuer { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public UserPermissions TokenPermissions { get; set; }

    public UserPermissions ExtraPermissions { get; set; }

    public bool Disabled { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }
}
