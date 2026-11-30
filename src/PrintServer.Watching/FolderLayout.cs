using PrintServer.Core.Printing;
using PrintServer.Core.Queue;

namespace PrintServer.Watching;

public static class FolderLayout
{
    public static bool IsUsablePrinterFolder(string name) =>
        name is not null
        && name.Length is > 0 and <= 128
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name.Trim() == name
        && name is not ("." or "..")
        && !QueueFolders.Reserved.Contains(name, StringComparer.OrdinalIgnoreCase)
        && !PrintOptionFolders.TryApply(name, PrintOptions.Default, out _);

    public static IReadOnlyList<string> Ensure(string root, IEnumerable<string> printerNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(printerNames);

        var created = new List<string>();
        var printerFolders = new[] { QueueFolders.DefaultPrinter }
            .Concat(printerNames.Where(IsUsablePrinterFolder).Distinct(StringComparer.OrdinalIgnoreCase));
        foreach (var printer in printerFolders)
        {
            foreach (var relative in PrintOptionFolders.Layout)
            {
                var path = Path.Combine(root, printer, relative);
                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                    created.Add(path);
                }
            }
        }

        return created;
    }
}
