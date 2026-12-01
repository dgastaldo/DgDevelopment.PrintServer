namespace PrintServer.Core.Accounts;

public sealed record LocalUser(
    Guid Id,
    string Name,
    string PasswordHash,
    UserPermissions Permissions,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt,
    int FailedAttempts,
    DateTimeOffset? LockedUntil,
    bool Disabled);
