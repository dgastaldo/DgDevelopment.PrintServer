namespace PrintServer.WebUi;

/// <summary>
/// The page language lives in the address: English is the default and has no prefix (<c>/jobs</c>),
/// every other language has its code as the first segment (<c>/it/jobs</c>).
/// </summary>
public static class UiLanguage
{
    public const string Default = "en";

    /// <summary>Languages the page is available in; the first one is the default.</summary>
    public static IReadOnlyList<string> Supported { get; } = [Default, "it"];

    /// <summary>The language of an address relative to the base address (<c>it/jobs?x=1</c>).</summary>
    public static string FromPath(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var segment = FirstSegment(relativePath);
        return Supported.FirstOrDefault(language => language != Default && string.Equals(language, segment, StringComparison.OrdinalIgnoreCase)) ?? Default;
    }

    /// <summary>The same address without any language prefix, starting with a slash (<c>/jobs?x=1</c>).</summary>
    public static string Strip(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var language = FromPath(relativePath);
        var path = relativePath.TrimStart('/');
        if (language != Default)
        {
            path = path[language.Length..];
        }

        return path.Length == 0 || path[0] == '?' || path[0] == '#' ? "/" + path : "/" + path.TrimStart('/');
    }

    /// <summary>Puts <paramref name="language"/> in front of a path that starts with a slash.</summary>
    public static string Link(string language, string path)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(path);

        if (language == Default || !Supported.Contains(language))
        {
            return path;
        }

        return path is "/" ? "/" + language : "/" + language + path;
    }

    private static string FirstSegment(string relativePath)
    {
        var path = relativePath.TrimStart('/');
        var end = path.IndexOfAny(['/', '?', '#']);
        return end < 0 ? path : path[..end];
    }
}
