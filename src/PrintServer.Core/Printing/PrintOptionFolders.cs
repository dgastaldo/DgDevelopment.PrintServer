using System.Globalization;
using System.Text.RegularExpressions;

namespace PrintServer.Core.Printing;

public static partial class PrintOptionFolders
{
    public const int MaxCopies = 99;

    public const int LayoutMaxCopies = 5;

    public const string CollatedSuffix = "-collated";

    public const string UncollatedSuffix = "-uncollated";

    public const string Portrait = "portrait";

    public const string Landscape = "landscape";

    public const string OneSided = "one-sided";

    public const string TwoSidedLongEdge = "two-sided-long-edge";

    public const string TwoSidedShortEdge = "two-sided-short-edge";

    public static IReadOnlyList<string> All { get; } = [Portrait, Landscape, OneSided, TwoSidedLongEdge, TwoSidedShortEdge];

    public static IReadOnlyList<string> CopiesLayout { get; } = BuildCopiesLayout();

    public static IReadOnlyList<string> Layout { get; } = BuildLayout();

    public static string? CopiesFolderFor(int copies, bool collate)
    {
        if (copies < 2)
        {
            return null;
        }

        return copies.ToString(CultureInfo.InvariantCulture) + (collate ? CollatedSuffix : UncollatedSuffix);
    }

    public static bool TryParseCopies(string folderName, out int copies, out bool collate)
    {
        ArgumentNullException.ThrowIfNull(folderName);

        copies = 0;
        collate = false;
        var match = CopiesFolder().Match(folderName);
        if (!match.Success)
        {
            return false;
        }

        copies = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
        if (copies is < 1 or > MaxCopies)
        {
            return false;
        }

        collate = match.Groups["kind"].Value.Equals("collated", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static string[] BuildCopiesLayout()
    {
        var folders = new List<string> { "1" };
        for (var copies = 2; copies <= LayoutMaxCopies; copies++)
        {
            folders.Add(CopiesFolderFor(copies, collate: true)!);
            folders.Add(CopiesFolderFor(copies, collate: false)!);
        }

        return [.. folders];
    }

    private static string[] BuildLayout()
    {
        var folders = new List<string>();
        foreach (var duplex in new[] { OneSided, TwoSidedLongEdge, TwoSidedShortEdge })
        {
            folders.Add(duplex);
            foreach (var orientation in new[] { Portrait, Landscape })
            {
                folders.Add(Path.Combine(duplex, orientation));
                folders.AddRange(CopiesLayout.Select(copies => Path.Combine(duplex, orientation, copies)));
            }
        }

        return [.. folders];
    }

    [GeneratedRegex(@"^(?<n>[0-9]{1,3})(-(?<kind>collated|uncollated))?$", RegexOptions.IgnoreCase)]
    private static partial Regex CopiesFolder();

    public static string? FolderFor(PageOrientation orientation) => orientation switch
    {
        PageOrientation.Portrait => Portrait,
        PageOrientation.Landscape => Landscape,
        _ => null,
    };

    public static string? FolderFor(DuplexMode duplex) => duplex switch
    {
        DuplexMode.OneSided => OneSided,
        DuplexMode.TwoSidedLongEdge => TwoSidedLongEdge,
        DuplexMode.TwoSidedShortEdge => TwoSidedShortEdge,
        _ => null,
    };

    public static bool TryApply(string folderName, PrintOptions current, out PrintOptions applied)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        ArgumentNullException.ThrowIfNull(current);

        if (TryParseCopies(folderName, out var copies, out var collate))
        {
            applied = current with { Copies = copies, Collate = collate };
            return true;
        }

        applied = folderName.ToUpperInvariant() switch
        {
            "PORTRAIT" => current with { Orientation = PageOrientation.Portrait },
            "LANDSCAPE" => current with { Orientation = PageOrientation.Landscape },
            "ONE-SIDED" => current with { Duplex = DuplexMode.OneSided },
            "TWO-SIDED-LONG-EDGE" => current with { Duplex = DuplexMode.TwoSidedLongEdge },
            "TWO-SIDED-SHORT-EDGE" => current with { Duplex = DuplexMode.TwoSidedShortEdge },
            _ => current,
        };
        return !ReferenceEquals(applied, current);
    }
}
