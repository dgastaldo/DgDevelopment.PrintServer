using PrintServer.Core.Accounts;

namespace PrintServer.WebUi.Authentication;

/// <summary>The names the permissions have in the token and in the claims (configurable), and the flags they stand for.</summary>
internal static class PermissionNames
{
    public static UserPermissions FromValues(IEnumerable<string> values, WebUiOptions options)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(options);

        var result = UserPermissions.None;
        foreach (var value in values)
        {
            result |= FlagOf(value, options);
        }

        return result;
    }

    public static IEnumerable<string> ToValues(UserPermissions permissions, WebUiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (var (flag, value) in Table(options))
        {
            if (permissions.HasFlag(flag))
            {
                yield return value;
            }
        }
    }

    private static UserPermissions FlagOf(string value, WebUiOptions options) =>
        Table(options).FirstOrDefault(item => string.Equals(item.Value, value, StringComparison.Ordinal)).Flag;

    private static (UserPermissions Flag, string Value)[] Table(WebUiOptions options) =>
    [
        (UserPermissions.View, options.ViewPermission),
        (UserPermissions.Manage, options.ManagePermission),
        (UserPermissions.Add, options.AddPermission),
        (UserPermissions.Admin, options.AdminPermission),
    ];
}
