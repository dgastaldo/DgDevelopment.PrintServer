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
            WriteFront(source, frontPdf);
            WriteBack(source, backPdf, settings.ReverseBackPages, rotate);
            return DuplexSplitResult.Success(count);
        }
        catch (Exception ex) when (ex is PdfSharpException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotImplementedException or NotSupportedException)
        {
            return DuplexSplitResult.Failure($"The PDF could not be split for two-sided printing: {ex.Message}");
        }
    }

    private static void WriteFront(PdfDocument source, string path)
    {
        using var front = new PdfDocument();
        for (var index = 0; index < source.PageCount; index += 2)
        {
            front.AddPage(source.Pages[index]);
        }

        front.Save(path);
    }

    private static void WriteBack(PdfDocument source, string path, bool reverse, bool rotate)
    {
        var pages = new List<PdfPage?>();
        for (var index = 1; index < source.PageCount; index += 2)
        {
            pages.Add(source.Pages[index]);
        }

        if (source.PageCount % 2 == 1)
        {
            pages.Add(null);
        }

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
