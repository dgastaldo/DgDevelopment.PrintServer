using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PrintServer.Backends.Cups;
using PrintServer.Conversion;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Queue;
using PrintServer.WebUi;
using PrintServer.WebUi.Authentication;

namespace PrintServer.UnitTests;

public sealed class ManualDuplexTests : IDisposable
{
    static ManualDuplexTests() => PdfSharp.PdfSharpLicense.SetAgplLicense();

    private readonly QueueHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"printserver-duplex-{Guid.NewGuid():N}");

    public ManualDuplexTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static readonly PrintOptions LongEdge = new(Duplex: DuplexMode.TwoSidedLongEdge);

    private async Task<Job> QueuedAsync(PrintOptions options, string name = "a.pdf")
    {
        var file = _h.Drop("Office", name, "content") with { Options = options };
        var result = await _h.IntakeAsync(file);
        return await _h.GetAsync(result.JobId!.Value);
    }

    private Task RunAsync() => _h.Processor.RunOnceAsync(CancellationToken.None);

    private JobAdministrator Admin() => new(_h.Queue.Store, _h.Files, _h.Backend, NullLogger<JobAdministrator>.Instance);

    private void NoDuplexPrinter() =>
        _h.Backend.Printers[0] = new PrinterInfo("Office", IsDefault: true, PrinterAvailability.Ready, Duplex: DuplexSupport.NotSupported);

    [Fact]
    public async Task ABackendThatHasNoDuplexGetsTheFrontPagesOneSided()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge);

        await RunAsync();

        var request = Assert.Single(_h.Backend.Requests);
        Assert.EndsWith(".front.pdf", request.FilePath, StringComparison.Ordinal);
        Assert.Equal(DuplexMode.Default, request.Duplex);
        Assert.Equal(ManualDuplexPhase.Front, (await _h.GetAsync(job.Id)).DuplexPhase);
        Assert.Equal(DuplexMode.TwoSidedLongEdge, _h.Splitter.Calls[0].Mode);
    }

    [Fact]
    public async Task APrinterWithDuplexOrUnknownSupportIsAskedForTwoSidedPrinting()
    {
        _h.Backend.Printers[0] = new PrinterInfo("Office", IsDefault: true, PrinterAvailability.Ready, Duplex: DuplexSupport.Supported);
        await QueuedAsync(LongEdge);

        await RunAsync();

        var request = Assert.Single(_h.Backend.Requests);
        Assert.Equal(DuplexMode.TwoSidedLongEdge, request.Duplex);
        Assert.Empty(_h.Splitter.Calls);
    }

    [Fact]
    public async Task OneSidedJobsNeverUseTheManualMode()
    {
        NoDuplexPrinter();
        await QueuedAsync(new PrintOptions(Duplex: DuplexMode.OneSided));

        await RunAsync();

        Assert.Empty(_h.Splitter.Calls);
        Assert.Equal(DuplexMode.OneSided, Assert.Single(_h.Backend.Requests).Duplex);
    }

    [Fact]
    public async Task TheConfigurationCanForceThePrintersThatClaimDuplex()
    {
        _h.Backend.Printers[0] = new PrinterInfo("Office", IsDefault: true, PrinterAvailability.Ready, Duplex: DuplexSupport.Supported);
        _h.ManualDuplex.Printers.Add("office");
        await QueuedAsync(LongEdge);

        await RunAsync();

        Assert.EndsWith(".front.pdf", Assert.Single(_h.Backend.Requests).FilePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisablingTheAutomaticModeLeavesThePrinterAlone()
    {
        NoDuplexPrinter();
        _h.ManualDuplex.Enabled = false;
        await QueuedAsync(LongEdge);

        await RunAsync();

        Assert.Equal(DuplexMode.TwoSidedLongEdge, Assert.Single(_h.Backend.Requests).Duplex);
    }

    [Fact]
    public async Task WhenTheFrontIsPrintedTheJobWaitsForTheFlip()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge);
        await RunAsync();
        _h.Backend.Statuses["1"] = JobStatus.Completed;

        await RunAsync();

        var waiting = await _h.GetAsync(job.Id);
        Assert.Equal(JobState.AwaitingFlip, waiting.State);
        Assert.Null(waiting.BackendJobId);
        Assert.Single(_h.Backend.Requests);
    }

    [Fact]
    public async Task ContinuingPrintsTheBackPagesAndCompletesTheJob()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge);
        await RunAsync();
        _h.Backend.Statuses["1"] = JobStatus.Completed;
        await RunAsync();

        var result = await Admin().ContinueAsync(job.Id, CancellationToken.None);
        await RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(2, _h.Backend.Requests.Count);
        Assert.EndsWith(".back.pdf", _h.Backend.Requests[1].FilePath, StringComparison.Ordinal);
        Assert.Equal(DuplexMode.Default, _h.Backend.Requests[1].Duplex);

        _h.Backend.Statuses["2"] = JobStatus.Completed;
        await RunAsync();

        var done = await _h.GetAsync(job.Id);
        Assert.Equal(JobState.Completed, done.State);
        Assert.Empty(Directory.GetFiles(_h.Folder("Office"), "*.front.pdf", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_h.Folder("Office"), "*.back.pdf", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task OnlyAJobWaitingForTheFlipCanContinue()
    {
        var job = await QueuedAsync(PrintOptions.Default);

        var result = await Admin().ContinueAsync(job.Id, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.False((await Admin().ContinueAsync(Guid.NewGuid(), CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task ThePrinterStaysReservedWhileThePaperWaitsToBeFlipped()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge, "first.pdf");
        await RunAsync();
        _h.Backend.Statuses["1"] = JobStatus.Completed;
        await RunAsync();
        var other = await QueuedAsync(PrintOptions.Default, "other.pdf");

        await RunAsync();

        Assert.Single(_h.Backend.Requests);
        Assert.Equal(JobState.Pending, (await _h.GetAsync(other.Id)).State);

        await Admin().ContinueAsync(job.Id, CancellationToken.None);
        await RunAsync();

        Assert.EndsWith(".back.pdf", _h.Backend.Requests[1].FilePath, StringComparison.Ordinal);
        Assert.Equal(JobState.Pending, (await _h.GetAsync(other.Id)).State);
    }

    [Fact]
    public async Task ACancelledJobWaitingForTheFlipFreesThePrinter()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge);
        await RunAsync();
        _h.Backend.Statuses["1"] = JobStatus.Completed;
        await RunAsync();

        var result = await Admin().CancelAsync(job.Id, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(JobState.Cancelled, (await _h.GetAsync(job.Id)).State);
        Assert.Empty(Directory.GetFiles(_h.Folder("Office"), "*.front.pdf", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ASinglePageDocumentIsPrintedAsItIs()
    {
        NoDuplexPrinter();
        _h.Splitter.PageCount = 1;
        var job = await QueuedAsync(LongEdge);

        await RunAsync();

        var request = Assert.Single(_h.Backend.Requests);
        Assert.Equal(job.DocumentPath, request.FilePath);
        Assert.Equal(ManualDuplexPhase.None, (await _h.GetAsync(job.Id)).DuplexPhase);
    }

    [Fact]
    public async Task ADocumentThatCannotBeSplitFailsWithTheReason()
    {
        NoDuplexPrinter();
        _h.Splitter.FailWith = "The PDF could not be split for two-sided printing: broken.";
        var job = await QueuedAsync(LongEdge);

        await RunAsync();

        var failed = await _h.GetAsync(job.Id);
        Assert.Equal(JobState.Failed, failed.State);
        Assert.Contains("broken", failed.LastError, StringComparison.Ordinal);
        Assert.Empty(_h.Backend.Requests);
    }

    [Fact]
    public async Task RetryingAFailedManualJobStartsFromTheFrontAgain()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge);
        await RunAsync();
        await _h.Queue.Store.FailAsync(job.Id, "boom", CancellationToken.None);

        await _h.Queue.Store.RestartAsync(job.Id, CancellationToken.None);

        Assert.Equal(ManualDuplexPhase.None, (await _h.GetAsync(job.Id)).DuplexPhase);
    }

    [Fact]
    public async Task RecoveryPutsAFrontJobThatFinishedWhileDownIntoTheFlipState()
    {
        NoDuplexPrinter();
        var job = await QueuedAsync(LongEdge);
        await RunAsync();
        _h.Backend.Statuses["1"] = JobStatus.Completed;

        await _h.Recovery.RecoverAsync(CancellationToken.None);

        Assert.Equal(JobState.AwaitingFlip, (await _h.GetAsync(job.Id)).State);
    }

    [Theory]
    [InlineData(DuplexMode.TwoSidedLongEdge, true)]
    [InlineData(DuplexMode.TwoSidedShortEdge, true)]
    [InlineData(DuplexMode.OneSided, false)]
    [InlineData(DuplexMode.Default, false)]
    public void TheManualModeIsOnlyForTwoSidedRequests(DuplexMode mode, bool expected)
    {
        var printer = new PrinterInfo("P", false, PrinterAvailability.Ready, Duplex: DuplexSupport.NotSupported);

        Assert.Equal(expected, new ManualDuplexOptions().AppliesTo(printer, mode));
    }

    [Theory]
    [InlineData("Duplex/2-Sided Printing: *None DuplexNoTumble DuplexTumble", DuplexSupport.Supported)]
    [InlineData("PageSize/Media Size: *A4 Letter\nKD03Duplex/Duplex: *Off On", DuplexSupport.Supported)]
    [InlineData("PageSize/Media Size: *A4 Letter\nResolution/Resolution: *600dpi", DuplexSupport.NotSupported)]
    [InlineData("", DuplexSupport.Unknown)]
    public void CupsOptionsTellWhetherThePrinterHasDuplex(string output, DuplexSupport expected) =>
        Assert.Equal(expected, CupsOutputParser.ParseDuplexSupport(output));

    [Fact]
    public async Task TheCupsBackendReportsAPrinterWithoutDuplexOptions()
    {
        var runner = new ScriptedProcessRunner()
            .Returns(0, "printer A is idle.  enabled since x\nsystem default destination: A\n")
            .Returns(0, "PageSize/Media Size: *A4 Letter\n");
        var backend = new CupsBackend(runner, Options.Create(new CupsOptions { LpoptionsPath = "lpoptions-bin" }));

        var printer = Assert.Single(await backend.ListPrintersAsync(CancellationToken.None));

        Assert.Equal(DuplexSupport.NotSupported, printer.Duplex);
        Assert.Equal("lpoptions-bin", runner.Calls[1].FileName);
        Assert.Equal(["-p", "A", "-l"], runner.Calls[1].Arguments);
    }

    [Fact]
    public async Task TheCupsBackendLeavesDuplexUnknownWhenTheOptionsCannotBeRead()
    {
        var runner = new ScriptedProcessRunner()
            .Returns(0, "printer A is idle.  enabled since x\n")
            .Returns(1, "", "lpoptions: error");
        var backend = new CupsBackend(runner, Options.Create(new CupsOptions()));

        var printer = Assert.Single(await backend.ListPrintersAsync(CancellationToken.None));

        Assert.Equal(DuplexSupport.Unknown, printer.Duplex);
    }

    [Fact]
    public async Task TheCupsBackendAsksForTheOptionsOnlyOncePerPeriod()
    {
        var runner = new ScriptedProcessRunner()
            .Returns(0, "printer A is idle.  enabled since x\n")
            .Returns(0, "PageSize/Media Size: *A4\n")
            .Returns(0, "printer A is idle.  enabled since x\n");
        var backend = new CupsBackend(runner, Options.Create(new CupsOptions()));

        await backend.ListPrintersAsync(CancellationToken.None);
        var second = Assert.Single(await backend.ListPrintersAsync(CancellationToken.None));

        Assert.Equal(DuplexSupport.NotSupported, second.Duplex);
        Assert.Equal(3, runner.Calls.Count);
    }

    private string MakePdf(int pages)
    {
        var path = Path.Combine(_folder, $"source-{pages}.pdf");
        using var document = new PdfDocument();
        for (var index = 1; index <= pages; index++)
        {
            var page = document.AddPage();
            page.Width = XUnitPoint(100 + index);
            page.Height = XUnitPoint(200);
        }

        document.Save(path);
        return path;
    }

    private static PdfSharp.Drawing.XUnitPt XUnitPoint(double value) => PdfSharp.Drawing.XUnitPt.FromPoint(value);

    private static int[] Widths(string path)
    {
        using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return [.. document.Pages.Cast<PdfPage>().Select(page => (int)Math.Round(page.Width.Point))];
    }

    private static int[] Rotations(string path)
    {
        using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return [.. document.Pages.Cast<PdfPage>().Select(page => page.Rotate)];
    }

    private (string Front, string Back) Outputs(int pages) =>
        (Path.Combine(_folder, $"front-{pages}.pdf"), Path.Combine(_folder, $"back-{pages}.pdf"));

    [Fact]
    public void AnEvenDocumentIsSplitIntoOddPagesAndReversedEvenPages()
    {
        var source = MakePdf(4);
        var (front, back) = Outputs(4);

        var result = new PdfDuplexSplitter().Split(source, front, back, DuplexMode.TwoSidedLongEdge, new DuplexSplitSettings(true, false));

        Assert.True(result.Succeeded);
        Assert.Equal(4, result.PageCount);
        Assert.Equal([101, 103], Widths(front));
        Assert.Equal([104, 102], Widths(back));
        Assert.Equal([0, 0], Rotations(back));
    }

    [Fact]
    public void AnOddDocumentGetsABlankBackForTheLastSheet()
    {
        var source = MakePdf(5);
        var (front, back) = Outputs(5);

        new PdfDuplexSplitter().Split(source, front, back, DuplexMode.TwoSidedLongEdge, new DuplexSplitSettings(true, false));

        Assert.Equal([101, 103, 105], Widths(front));
        Assert.Equal([105, 104, 102], Widths(back));
    }

    [Fact]
    public void TheBackPagesCanKeepTheirOrder()
    {
        var source = MakePdf(4);
        var (front, back) = Outputs(4);

        new PdfDuplexSplitter().Split(source, front, back, DuplexMode.TwoSidedLongEdge, new DuplexSplitSettings(false, false));

        Assert.Equal([102, 104], Widths(back));
    }

    [Theory]
    [InlineData(DuplexMode.TwoSidedLongEdge, false, 0)]
    [InlineData(DuplexMode.TwoSidedLongEdge, true, 180)]
    [InlineData(DuplexMode.TwoSidedShortEdge, false, 180)]
    [InlineData(DuplexMode.TwoSidedShortEdge, true, 0)]
    public void TheBackPagesAreTurnedAroundForTheOtherBindingEdge(DuplexMode mode, bool rotate, int expected)
    {
        var source = MakePdf(2);
        var (front, back) = Outputs(2);

        new PdfDuplexSplitter().Split(source, front, back, mode, new DuplexSplitSettings(true, rotate));

        Assert.Equal([expected], Rotations(back));
    }

    [Fact]
    public void ASinglePageNeedsNoSplit()
    {
        var source = MakePdf(1);
        var (front, back) = Outputs(1);

        var result = new PdfDuplexSplitter().Split(source, front, back, DuplexMode.TwoSidedLongEdge, new DuplexSplitSettings(true, false));

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.PageCount);
        Assert.False(File.Exists(front));
    }

    [Fact]
    public void ABrokenPdfIsReportedNotThrown()
    {
        var source = Path.Combine(_folder, "broken.pdf");
        File.WriteAllText(source, "not a pdf");
        var (front, back) = Outputs(0);

        var result = new PdfDuplexSplitter().Split(source, front, back, DuplexMode.TwoSidedLongEdge, new DuplexSplitSettings(true, false));

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
    }

    private static async Task<bool> AllowedAsync(string policy, params ClaimsIdentity[] identities)
    {
        var services = new ServiceCollection();
        services.AddAuthorization(authorization => WebUiAuthorization.AddPolicies(authorization, new WebUiOptions()));
        services.AddLogging();
        using var provider = services.BuildServiceProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        return (await authorization.AuthorizeAsync(new ClaimsPrincipal(identities), policy)).Succeeded;
    }

    private static ClaimsIdentity Identity(string? scheme, params string[] permissions) =>
        new(permissions.Select(p => new Claim(WebUiPermissions.ClaimType, p)), scheme);

    [Fact]
    public async Task ThePageOpenedOnThisMachineWithoutALoginCanContinueAJob() =>
        Assert.True(await AllowedAsync(WebUiPermissions.FlipPolicy, Identity("Loopback", new WebUiOptions().ViewPermission)));

    [Fact]
    public async Task ASignedInManagerCanContinueAJob() =>
        Assert.True(await AllowedAsync(WebUiPermissions.FlipPolicy, Identity("Cookies", new WebUiOptions().ManagePermission)));

    [Fact]
    public async Task ASignedInViewerCannotContinueAJob() =>
        Assert.False(await AllowedAsync(WebUiPermissions.FlipPolicy, Identity("Cookies", new WebUiOptions().ViewPermission)));
}
