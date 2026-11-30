using System.Text;
using Microsoft.Extensions.Options;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PrintServer.Backends.Cups;
using PrintServer.Backends.Ipp;
using PrintServer.Conversion;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Queue;
using PrintServer.WebUi;

namespace PrintServer.UnitTests;

public sealed class CopiesTests : IDisposable
{
    static CopiesTests() => PdfSharp.PdfSharpLicense.SetAgplLicense();

    private readonly QueueHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"printserver-copies-{Guid.NewGuid():N}");
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"printserver copies {Guid.NewGuid():N}.pdf");

    public CopiesTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(_file, "PDFDATA");
    }

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
        File.Delete(_file);
    }

    [Theory]
    [InlineData("1", 1, false)]
    [InlineData("2", 2, false)]
    [InlineData("2-collated", 2, true)]
    [InlineData("3-uncollated", 3, false)]
    [InlineData("5-COLLATED", 5, true)]
    [InlineData("99", 99, false)]
    public void CopiesFoldersSetTheNumberAndTheCollation(string folder, int copies, bool collate)
    {
        Assert.True(PrintOptionFolders.TryApply(folder, PrintOptions.Default, out var applied));

        Assert.Equal(copies, applied.Copies);
        Assert.Equal(collate, applied.Collate);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("2-sorted")]
    [InlineData("-2")]
    [InlineData("two")]
    [InlineData("1000")]
    public void OtherNamesAreNotCopiesFolders(string folder) =>
        Assert.False(PrintOptionFolders.TryApply(folder, PrintOptions.Default, out _));

    [Theory]
    [InlineData(1, false, null)]
    [InlineData(1, true, null)]
    [InlineData(2, true, "2-collated")]
    [InlineData(4, false, "4-uncollated")]
    public void TheFolderOfTheCopiesIsTheOneTheWatcherReads(int copies, bool collate, string? expected) =>
        Assert.Equal(expected, PrintOptionFolders.CopiesFolderFor(copies, collate));

    [Fact]
    public async Task CupsAsksForCollatedCopies()
    {
        var runner = new ScriptedProcessRunner().Returns(0, "request id is Office-7 (1 file(s))\n");
        var backend = new CupsBackend(runner, Options.Create(new CupsOptions()));

        await backend.PrintAsync(new PrintRequest(_file, "Office", 2, "Job", Collate: true), CancellationToken.None);

        Assert.Equal(["-d", "Office", "-n", "2", "-t", "Job", "-o", "collate=true", Path.GetFullPath(_file)], Assert.Single(runner.Calls).Arguments);
    }

    [Fact]
    public async Task CupsLeavesCollationAloneForASingleCopy()
    {
        var runner = new ScriptedProcessRunner().Returns(0, "request id is Office-7 (1 file(s))\n");
        var backend = new CupsBackend(runner, Options.Create(new CupsOptions()));

        await backend.PrintAsync(new PrintRequest(_file, "Office", 1, "Job", Collate: true), CancellationToken.None);

        Assert.DoesNotContain("collate=true", Assert.Single(runner.Calls).Arguments);
    }

    [Theory]
    [InlineData(true, "separate-documents-collated-copies")]
    [InlineData(false, "separate-documents-uncollated-copies")]
    public async Task IppSendsTheCollationOfSeveralCopies(bool collate, string expected)
    {
        var handler = new ScriptedHttpHandler().Respond(IppResponseWriter.JobCreated(5));
        using var http = new HttpClient(handler);
        var options = new IppOptions();
        options.Printers.Add(new IppPrinterOptions { Name = "Office", Uri = new Uri("ipp://office.local/ipp/print") });
        using var backend = new IppBackend(http, Options.Create(options));

        await backend.PrintAsync(new PrintRequest(_file, "Office", 3, "Job", Collate: collate), CancellationToken.None);

        var text = Encoding.ASCII.GetString(Assert.Single(handler.Requests).Body);
        Assert.Contains("multiple-document-handling", text, StringComparison.Ordinal);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheWorkerPassesTheCopiesAndTheCollationToThePrinter()
    {
        var file = _h.Drop("Office", "a.pdf", "content") with { Options = new PrintOptions(Copies: 3, Collate: true) };
        await _h.IntakeAsync(file);

        await _h.Processor.RunOnceAsync(CancellationToken.None);

        var request = Assert.Single(_h.Backend.Requests);
        Assert.Equal(3, request.Copies);
        Assert.True(request.Collate);
    }

    [Fact]
    public async Task ManualTwoSidedPrintingExpandsTheCopiesInTheFilesAndPrintsEachOnce()
    {
        _h.Backend.Printers[0] = new PrinterInfo("Office", IsDefault: true, PrinterAvailability.Ready, Duplex: DuplexSupport.NotSupported);
        var options = new PrintOptions(Duplex: DuplexMode.TwoSidedLongEdge, Copies: 2, Collate: true);
        await _h.IntakeAsync(_h.Drop("Office", "a.pdf", "content") with { Options = options });

        await _h.Processor.RunOnceAsync(CancellationToken.None);

        Assert.Equal(2, _h.Splitter.Calls[0].Settings.Copies);
        Assert.True(_h.Splitter.Calls[0].Settings.Collate);
        Assert.Equal(1, Assert.Single(_h.Backend.Requests).Copies);
    }

    private string MakePdf(int pages)
    {
        var path = Path.Combine(_folder, $"source-{pages}.pdf");
        using var document = new PdfDocument();
        for (var index = 1; index <= pages; index++)
        {
            var page = document.AddPage();
            page.Width = PdfSharp.Drawing.XUnitPt.FromPoint(100 + index);
            page.Height = PdfSharp.Drawing.XUnitPt.FromPoint(200);
        }

        document.Save(path);
        return path;
    }

    private static int[] Widths(string path)
    {
        using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return [.. document.Pages.Cast<PdfPage>().Select(page => (int)Math.Round(page.Width.Point))];
    }

    private (string Front, string Back) Split(int pages, int copies, bool collate, bool reverse)
    {
        var front = Path.Combine(_folder, $"front-{pages}-{copies}-{collate}.pdf");
        var back = Path.Combine(_folder, $"back-{pages}-{copies}-{collate}.pdf");
        var result = new PdfDuplexSplitter().Split(MakePdf(pages), front, back, DuplexMode.TwoSidedLongEdge, new DuplexSplitSettings(reverse, false, copies, collate));
        Assert.True(result.Succeeded);
        return (front, back);
    }

    [Fact]
    public void CollatedCopiesRepeatTheWholeSetOfSheets()
    {
        var (front, back) = Split(4, 2, collate: true, reverse: false);

        Assert.Equal([101, 103, 101, 103], Widths(front));
        Assert.Equal([102, 104, 102, 104], Widths(back));
    }

    [Fact]
    public void UncollatedCopiesRepeatEverySheetTogether()
    {
        var (front, back) = Split(4, 2, collate: false, reverse: false);

        Assert.Equal([101, 101, 103, 103], Widths(front));
        Assert.Equal([102, 102, 104, 104], Widths(back));
    }

    [Fact]
    public void TheBackOfTheCopiesFollowsTheSameOrderReversed()
    {
        var (front, back) = Split(4, 2, collate: true, reverse: true);

        Assert.Equal([101, 103, 101, 103], Widths(front));
        Assert.Equal([104, 102, 104, 102], Widths(back));
    }

    [Fact]
    public void AnOddDocumentKeepsABlankBackOnEachCopyOfTheLastSheet()
    {
        var (front, back) = Split(3, 2, collate: true, reverse: false);

        Assert.Equal([101, 103, 101, 103], Widths(front));
        Assert.Equal([102, 103, 102, 103], Widths(back));
    }

    [Theory]
    [InlineData(1, false, "Defaults")]
    [InlineData(3, true, "3 copies (collated)")]
    [InlineData(2, false, "2 copies (uncollated)")]
    public void ThePageShowsTheCopies(int copies, bool collate, string expected)
    {
        var text = PrintServer.UnitTests.WebUi.TestText.Create();

        Assert.Equal(expected, text.Options(new PrintOptions(Copies: copies, Collate: collate)));
    }
}
