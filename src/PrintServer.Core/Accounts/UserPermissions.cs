namespace PrintServer.Core.Accounts;

[Flags]
public enum UserPermissions
{
    None = 0,
    View = 1,
    Manage = 2,
    Add = 4,
    Admin = 8,
}

public static class UserPermissionNames
{
    private static readonly (UserPermissions Flag, string Name)[] Names =
    [
        (UserPermissions.View, "view"),
        (UserPermissions.Manage, "manage"),
        (UserPermissions.Add, "add"),
        (UserPermissions.Admin, "admin"),
    ];

    public static string Format(UserPermissions permissions) =>
        string.Join(',', Names.Where(item => permissions.HasFlag(item.Flag)).Select(item => item.Name));

    public static bool TryParse(string? text, out UserPermissions permissions)
    {
        permissions = UserPermissions.None;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var part in text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Names.FirstOrDefault(item => string.Equals(item.Name, part, StringComparison.OrdinalIgnoreCase));
            if (match.Name is null)
            {
                permissions = UserPermissions.None;
                return false;
            }

            permissions |= match.Flag;
        }

        return permissions != UserPermissions.None;
    }
}
