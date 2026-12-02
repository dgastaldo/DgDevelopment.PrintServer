namespace PrintServer.Core.Accounts;

/// <summary>
/// A user that signed in through the identity provider. The account lives in the provider; PrintServer only remembers who came,
/// the permissions of the last token and what the administrator granted or blocked here.
/// </summary>
public sealed record ExternalUser(
    Guid Id,
    string Issuer,
    string Subject,
    string Name,
    UserPermissions TokenPermissions,
    UserPermissions ExtraPermissions,
    bool Disabled,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt)
{
    public UserPermissions Effective => TokenPermissions | ExtraPermissions;
}
