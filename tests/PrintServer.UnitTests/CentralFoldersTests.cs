using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Core.Watching;
using PrintServer.Queue;
using PrintServer.Watching;

namespace PrintServer.UnitTests;

public sealed class CentralFoldersTests : IDisposable
{
    private readonly QueueHarness _h = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"printserver-layout-{Guid.NewGuid():N}");

    public CentralFoldersTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _h.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private DetectedFile Central(string? printer, string name, string subfolder = "landscape")
    {
        var file = _h.Drop(printer is null ? subfolder : Path.Combine(printer, subfolder), name, "content");
        return (file with { PrinterName = printer }) with { QueueRoot = _h.Inbox };
    }

    private Task RunAsync() => _h.Processor.RunOnceAsync(CancellationToken.None);

    private static IEnumerable<string> Directories(string root, string name) =>
        Directory.GetDirectories(root, name, SearchOption.AllDirectories);

    [Fact]
    public async Task TheProcessingFolderIsOneFolderInTheRoot()
    {
        var result = await _h.IntakeAsync(Central("Office", "a.pdf"));

        var job = await _h.GetAsync(result.JobId!.Value);
        Assert.Equal(Path.Combine(_h.Inbox, "processing", job.Id.ToString("N"), "a.pdf"), job.DocumentPath);
        Assert.True(File.Exists(job.DocumentPath));
        Assert.Equal(_h.Inbox, job.QueueRoot);
        Assert.DoesNotContain(Directories(_h.Inbox, "processing"), directory => directory != Path.Combine(_h.Inbox, "processing"));
    }

    [Fact]
    public async Task ACompletedJobEndsInTheProcessedFolderOfTheRoot()
    {
        var result = await _h.IntakeAsync(Central("Office", "a.pdf", Path.Combine("two-sided-long-edge", "landscape")));
        await RunAsync();
        _h.Backend.Statuses["1"] = JobStatus.Completed;

        await RunAsync();

        var job = await _h.GetAsync(result.JobId!.Value);
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(Path.Combine(_h.Inbox, "processed", "a.pdf"), job.DocumentPath);
        Assert.Empty(Directories(_h.Inbox, "processed").Where(directory => directory != Path.Combine(_h.Inbox, "processed")));
    }

    [Fact]
    public async Task DuplicatesAndFailuresAlsoGoToTheRoot()
    {
        var first = await _h.IntakeAsync(Central("Office", "a.pdf"));
        var duplicate = await _h.IntakeAsync(Central("Office", "a.pdf"));

        Assert.Equal(IntakeOutcome.Duplicate, duplicate.Outcome);
        Assert.Equal(1, Directory.GetFiles(Path.Combine(_h.Inbox, "duplicates")).Length);

        await _h.Queue.Store.FailAsync(first.JobId!.Value, "boom", CancellationToken.None);
        var failed = await _h.GetAsync(first.JobId.Value);
        Assert.True(failed.QueueRoot.Length > 0);
    }

    [Fact]
    public async Task RetryingPutsTheFileBackInTheProcessingFolderOfTheRoot()
    {
        var result = await _h.IntakeAsync(Central("Office", "a.pdf"));
        var admin = new JobAdministrator(_h.Queue.Store, _h.Files, _h.Backend, NullLogger<JobAdministrator>.Instance);
        await admin.CancelAsync(result.JobId!.Value, CancellationToken.None);
        var cancelled = await _h.GetAsync(result.JobId.Value);
        Assert.Equal(Path.Combine(_h.Inbox, "cancelled", "a.pdf"), cancelled.DocumentPath);

        var retried = await admin.RetryAsync(result.JobId.Value, CancellationToken.None);

        Assert.True(retried.Succeeded);
        var job = await _h.GetAsync(result.JobId.Value);
        Assert.Equal(Path.Combine(_h.Inbox, "processing", result.JobId.Value.ToString("N"), "a.pdf"), job.DocumentPath);
        Assert.True(File.Exists(job.DocumentPath));
    }

    [Fact]
    public async Task AJobFromBeforeTheChangeKeepsUsingItsOwnFolder()
    {
        var file = _h.Drop("Office", "old.pdf", "content");
        var result = await _h.IntakeAsync(file);

        var job = await _h.GetAsync(result.JobId!.Value);

        Assert.Equal(string.Empty, job.QueueRoot);
        Assert.Equal(Path.Combine(_h.Folder("Office"), "processing", job.Id.ToString("N"), "old.pdf"), job.DocumentPath);
    }

    [Fact]
    public void TheFixedLayoutIsCreatedForTheDefaultPrinterAndEveryPrinter()
    {
        var created = FolderLayout.Ensure(_folder, ["Office"]);

        foreach (var printer in new[] { "default-printer", "Office" })
        {
            foreach (var path in new[]
            {
                "portrait", "landscape", "one-sided", "two-sided-long-edge", "two-sided-short-edge",
                Path.Combine("one-sided", "portrait"), Path.Combine("one-sided", "landscape"),
                Path.Combine("two-sided-long-edge", "portrait"), Path.Combine("two-sided-long-edge", "landscape"),
                Path.Combine("two-sided-short-edge", "portrait"), Path.Combine("two-sided-short-edge", "landscape"),
            })
            {
                Assert.True(Directory.Exists(Path.Combine(_folder, printer, path)), $"{printer}/{path}");
            }
        }

        Assert.Equal(22, created.Count);
        Assert.Empty(FolderLayout.Ensure(_folder, ["Office"]));
        Assert.False(Directory.Exists(Path.Combine(_folder, "processing")));
    }

    [Theory]
    [InlineData("processed")]
    [InlineData("default-printer")]
    [InlineData("landscape")]
    [InlineData("a/b")]
    [InlineData(" Office")]
    [InlineData("..")]
    public void PrintersWithUnusableFolderNamesAreSkipped(string name)
    {
        FolderLayout.Ensure(_folder, [name]);

        Assert.Equal(["default-printer"], Directory.GetDirectories(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void FilesInTheDefaultPrinterFolderUseTheDefaultPrinterAndTheirFolderOptions()
    {
        var path = Path.Combine(_folder, "default-printer", "two-sided-long-edge", "landscape");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "a.pdf"), "x");
        File.WriteAllText(Path.Combine(_folder, "root.pdf"), "x");
        var options = new WatcherOptions();

        var scanned = new FolderScanner(new PhysicalFileSystem(), new FileFilter(options), options).Scan(_folder);

        var inFolder = Assert.Single(scanned, file => file.Entry.Path.EndsWith("a.pdf", StringComparison.Ordinal));
        Assert.Null(inFolder.PrinterName);
        Assert.Equal(new PrintOptions(PageOrientation.Landscape, DuplexMode.TwoSidedLongEdge), inFolder.Options);
        Assert.Contains(scanned, file => file.Entry.Path.EndsWith("root.pdf", StringComparison.Ordinal) && file.PrinterName is null);
    }

    [Fact]
    public async Task TheServiceCreatesTheFoldersOfThePrintersThatAreNotTheDefault()
    {
        var backend = new ScriptedPrinterBackend();
        backend.Printers.Clear();
        backend.Printers.Add(new PrinterInfo("Main", IsDefault: true, PrinterAvailability.Ready));
        backend.Printers.Add(new PrinterInfo("Labels", IsDefault: false, PrinterAvailability.Ready));
        var services = new ServiceProviderOf(backend);
        var service = new FolderLayoutService(Options.Create(new WatcherOptions { Path = _folder }), services, NullLogger<FolderLayoutService>.Instance);

        await service.EnsureOnceAsync(CancellationToken.None);

        Assert.True(Directory.Exists(Path.Combine(_folder, "Labels", "two-sided-long-edge", "landscape")));
        Assert.True(Directory.Exists(Path.Combine(_folder, "default-printer", "one-sided", "portrait")));
        Assert.False(Directory.Exists(Path.Combine(_folder, "Main")));
    }

    [Fact]
    public async Task ThePrinterListFailingStillCreatesTheDefaultPrinterFolders()
    {
        var backend = new ScriptedPrinterBackend { ThrowOnList = new InvalidOperationException("lpstat failed") };
        var service = new FolderLayoutService(Options.Create(new WatcherOptions { Path = _folder }), new ServiceProviderOf(backend), NullLogger<FolderLayoutService>.Instance);

        await service.EnsureOnceAsync(CancellationToken.None);

        Assert.True(Directory.Exists(Path.Combine(_folder, "default-printer", "landscape")));
    }

    private sealed class ServiceProviderOf(IPrinterBackend backend) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IPrinterBackend) ? backend : null;
    }
}
