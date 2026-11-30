using PdfSharp;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PrintServer.Core.Printing;

namespace PrintServer.Conversion;

public sealed class PdfDuplexSplitter : IDuplexSplitter
{
    static PdfDuplexSplitter()
    {
        PdfSharpLicense.SetAgplLicense();
    }

    public DuplexSplitResult Split(string sourcePdf, string frontPdf, string backPdf, DuplexMode mode, DuplexSplitSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePdf);
        ArgumentException.ThrowIfNullOrWhiteSpace(frontPdf);
        ArgumentException.ThrowIfNullOrWhiteSpace(backPdf);
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            using var source = PdfReader.Open(sourcePdf, PdfDocumentOpenMode.Import);
            var count = source.PageCount;
            if (count < 2)
            {
                return DuplexSplitResult.Success(count);
            }

            var rotate = settings.RotateBackPages ^ (mode == DuplexMode.TwoSidedShortEdge);
            var sheets = SheetOrder((count + 1) / 2, Math.Max(settings.Copies, 1), settings.Collate);
            WriteFront(source, frontPdf, sheets);
            WriteBack(source, backPdf, sheets, settings.ReverseBackPages, rotate);
            return DuplexSplitResult.Success(count);
        }
        catch (Exception ex) when (ex is PdfSharpException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotImplementedException or NotSupportedException)
        {
            return DuplexSplitResult.Failure($"The PDF could not be split for two-sided printing: {ex.Message}");
        }
    }

    private static List<int> SheetOrder(int sheets, int copies, bool collate)
    {
        var order = new List<int>(sheets * copies);
        if (collate)
        {
            for (var copy = 0; copy < copies; copy++)
            {
                order.AddRange(Enumerable.Range(0, sheets));
            }
        }
        else
        {
            foreach (var sheet in Enumerable.Range(0, sheets))
            {
                order.AddRange(Enumerable.Repeat(sheet, copies));
            }
        }

        return order;
    }

    private static void WriteFront(PdfDocument source, string path, List<int> sheets)
    {
        using var front = new PdfDocument();
        foreach (var sheet in sheets)
        {
            front.AddPage(source.Pages[2 * sheet]);
        }

        front.Save(path);
    }

    private static void WriteBack(PdfDocument source, string path, List<int> sheets, bool reverse, bool rotate)
    {
        var pages = sheets
            .Select(sheet => 2 * sheet + 1 < source.PageCount ? source.Pages[(2 * sheet) + 1] : null)
            .ToList();

        if (reverse)
        {
            pages.Reverse();
        }

        using var back = new PdfDocument();
        var template = source.Pages[source.PageCount - 1];
        foreach (var page in pages)
        {
            PdfPage added;
            if (page is null)
            {
                added = back.AddPage();
                added.Width = template.Width;
                added.Height = template.Height;
            }
            else
            {
                added = back.AddPage(page);
            }

            if (rotate)
            {
                added.Rotate = (added.Rotate + 180) % 360;
            }
        }

        back.Save(path);
    }
}
