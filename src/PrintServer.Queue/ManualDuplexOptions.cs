using PrintServer.Core.Printing;

namespace PrintServer.Queue;

public sealed class ManualDuplexOptions
{
    public const string SectionName = "Printing:ManualDuplex";

    public bool Enabled { get; set; } = true;

    public IList<string> Printers { get; } = [];

    public bool ReverseBackPages { get; set; } = true;

    public bool RotateBackPages { get; set; }

    public bool AppliesTo(PrinterInfo printer, DuplexMode mode)
    {
        ArgumentNullException.ThrowIfNull(printer);

        if (mode is not (DuplexMode.TwoSidedLongEdge or DuplexMode.TwoSidedShortEdge))
        {
            return false;
        }

        if (Printers.Any(name => string.Equals(name, printer.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return Enabled && printer.Duplex == DuplexSupport.NotSupported;
    }

    public DuplexSplitSettings ToSplitSettings(PrintOptions? options = null) =>
        new(ReverseBackPages, RotateBackPages, options?.Copies ?? 1, options?.Collate ?? false);
}
