using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PrintServer.Core.Printing;
using PrintServer.Core.Https;
using PrintServer.Core.Queue;
using PrintServer.Host;
using PrintServer.Queue;

namespace PrintServer.UnitTests;

public sealed class CliTests : IDisposable
{
    private readonly QueueHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<Guid> JobAsync(string name, JobState? state = null, string printer = "Office")
    {
        var result = await _h.IntakeAsync(_h.Drop(printer, name, "content of " + name));
        var id = result.JobId!.Value;
        if (state is { } target)
        {
            _h.Queue.SetState(id, target);
        }

        return id;
    }

    private async Task<(int Code, string Out, string Error)> RunAsync(string command, params string[] args)
    {
        var admin = new JobAdministrator(_h.Queue.Store, _h.Files, _h.Backend, NullLogger<JobAdministrator>.Instance);
        var services = new JobCommandServices(_h.Queue.Store, admin, _h.Backend.ListPrintersAsync);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await JobCommands.RunAsync(command, args, services, output, error, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    private async Task<(int Code, string Out)> StatusWithCertificateAsync(HttpsCertificateStatus? certificate, DateTimeOffset now, params string[] args)
    {
        var admin = new JobAdministrator(_h.Queue.Store, _h.Files, _h.Backend, NullLogger<JobAdministrator>.Instance);
        var services = new JobCommandServices(_h.Queue.Store, admin, _h.Backend.ListPrintersAsync, () => certificate, new ManualTimeProvider(now));
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await JobCommands.RunAsync("status", args, services, output, error, CancellationToken.None);
        return (code, output.ToString());
    }

    private static readonly DateTimeOffset CertificateNow = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(40, "valid until 2027-01-11 (40 days)")]
    [InlineData(5, "the renewal did not work")]
    [InlineData(-3, "EXPIRED on 2026-11-29")]
    public async Task StatusShowsWhenTheHttpsCertificateEnds(int daysLeft, string expected)
    {
        var certificate = new HttpsCertificateStatus("printserver.lan", CertificateNow.AddDays(daysLeft));

        var (code, output) = await StatusWithCertificateAsync(certificate, CertificateNow);

        Assert.Equal(0, code);
        Assert.Contains("HTTPS certificate", output, StringComparison.Ordinal);
        Assert.Contains(expected, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusSaysNothingAboutHttpsWithoutACertificateAndPutsItInTheJson()
    {
        var (_, text) = await StatusWithCertificateAsync(null, CertificateNow);
        var (_, none) = await StatusWithCertificateAsync(null, CertificateNow, "--json");
        var (_, some) = await StatusWithCertificateAsync(new HttpsCertificateStatus("x", CertificateNow.AddDays(10)), CertificateNow, "--json");

        Assert.DoesNotContain("HTTPS certificate", text, StringComparison.Ordinal);
        using var withoutCertificate = JsonDocument.Parse(none);
        using var withCertificate = JsonDocument.Parse(some);
        Assert.Equal(JsonValueKind.Null, withoutCertificate.RootElement.GetProperty("httpsCertificate").ValueKind);
        Assert.Equal(10, withCertificate.RootElement.GetProperty("httpsCertificate").GetProperty("daysLeft").GetInt32());
        Assert.False(withCertificate.RootElement.GetProperty("httpsCertificate").GetProperty("expired").GetBoolean());
    }

    [Fact]
    public async Task StatusCountsTheJobsOfEveryStateAndListsThePrinters()
    {
        await JobAsync("a.pdf");
        await JobAsync("b.pdf");
        await JobAsync("c.pdf", JobState.Failed);
        await JobAsync("d.pdf", JobState.AwaitingFlip);

        var (code, output, _) = await RunAsync("status");

        Assert.Equal(0, code);
        Assert.Matches(@"pending\s+2", output);
        Assert.Matches(@"failed\s+1", output);
        Assert.Matches(@"awaiting-flip\s+1", output);
        Assert.Matches(@"completed\s+0", output);
        Assert.Contains("Office (default): Ready, duplex: unknown", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusSaysWhenThePrinterHasNoDuplexAndWhenItHasProblems()
    {
        _h.Backend.Printers[0] = new PrinterInfo("Office", IsDefault: true, PrinterAvailability.Ready, PrinterIssues.PaperOut, DuplexSupport.NotSupported);

        var (_, output, _) = await RunAsync("status");

        Assert.Contains("duplex: no (manual two-sided printing)", output, StringComparison.Ordinal);
        Assert.Contains("problems: PaperOut", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusStillAnswersWhenThePrintersCannotBeRead()
    {
        _h.Backend.ThrowOnList = new InvalidOperationException("lpstat failed");

        var (code, output, _) = await RunAsync("status");

        Assert.Equal(0, code);
        Assert.Contains("unavailable: lpstat failed", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusAsJsonHasTheCountsAndThePrinters()
    {
        await JobAsync("a.pdf");
        await JobAsync("b.pdf", JobState.Stalled);

        var (_, output, _) = await RunAsync("status", "--json");

        using var document = JsonDocument.Parse(output);
        Assert.Equal(1, document.RootElement.GetProperty("jobs").GetProperty("pending").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("jobs").GetProperty("stalled").GetInt32());
        var printer = document.RootElement.GetProperty("printers")[0];
        Assert.Equal("Office", printer.GetProperty("name").GetString());
        Assert.True(printer.GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task QueueListsTheJobsAndTheTotal()
    {
        await JobAsync("alpha.pdf");
        await JobAsync("beta.pdf", JobState.Failed);
        await JobAsync("gamma.pdf");

        var all = await RunAsync("queue");
        var limited = await RunAsync("queue", "--limit", "2");
        var failed = await RunAsync("queue", "--state", "FAILED");
        var searched = await RunAsync("queue", "--search", "gam");

        Assert.Contains("3 of 3 jobs.", all.Out, StringComparison.Ordinal);
        Assert.Contains("alpha.pdf", all.Out, StringComparison.Ordinal);
        Assert.Contains("2 of 3 jobs.", limited.Out, StringComparison.Ordinal);
        Assert.Contains("beta.pdf", failed.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("alpha.pdf", failed.Out, StringComparison.Ordinal);
        Assert.Contains("1 of 1 jobs.", searched.Out, StringComparison.Ordinal);
        Assert.Contains("gamma.pdf", searched.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QueueSaysWhenThereAreNoJobs() =>
        Assert.Contains("No jobs.", (await RunAsync("queue")).Out, StringComparison.Ordinal);

    [Theory]
    [InlineData("--state", "nonsense")]
    [InlineData("--limit", "0")]
    [InlineData("--limit", "500")]
    [InlineData("--limit", "many")]
    public async Task QueueRefusesABadOption(string option, string value)
    {
        var (code, _, error) = await RunAsync("queue", option, value);

        Assert.Equal(2, code);
        Assert.NotEmpty(error);
    }

    [Fact]
    public async Task QueueAsJsonHasTheJobs()
    {
        await JobAsync("alpha.pdf");

        var (_, output, _) = await RunAsync("queue", "--json");

        using var document = JsonDocument.Parse(output);
        Assert.Equal(1, document.RootElement.GetProperty("total").GetInt32());
        Assert.Equal("alpha.pdf", document.RootElement.GetProperty("jobs")[0].GetProperty("fileName").GetString());
        Assert.Equal("pending", document.RootElement.GetProperty("jobs")[0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task JobShowsTheDetailsByFullIdAndByPrefix()
    {
        var id = await JobAsync("alpha.pdf", JobState.Failed);
        _h.Queue.SetState(id, JobState.Failed);

        var byId = await RunAsync("job", id.ToString());
        var byPrefix = await RunAsync("job", id.ToString("N")[..6]);
        var asJson = await RunAsync("job", id.ToString("N")[..8], "--json");

        Assert.Equal(0, byId.Code);
        Assert.Contains("alpha.pdf", byId.Out, StringComparison.Ordinal);
        Assert.Matches(@"State:\s+failed", byId.Out);
        Assert.Equal(byId.Out, byPrefix.Out);
        using var document = JsonDocument.Parse(asJson.Out);
        Assert.Equal(id, document.RootElement.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task JobRefusesAnIdItCannotUse()
    {
        await JobAsync("alpha.pdf");

        Assert.Equal(1, (await RunAsync("job", Guid.NewGuid().ToString())).Code);
        Assert.Contains("not a job id", (await RunAsync("job", "ab")).Error, StringComparison.Ordinal);
        Assert.Contains("not a job id", (await RunAsync("job", "zzzzzz")).Error, StringComparison.Ordinal);
        Assert.Equal(2, (await RunAsync("job")).Code);
        Assert.Equal(2, (await RunAsync("job", "a", "b")).Code);
    }

    [Fact]
    public async Task JobSaysWhenNoJobStartsWithThePrefix()
    {
        var id = await JobAsync("alpha.pdf");
        var other = id.ToString("N")[0] == 'f' ? "0000" : "ffff";
        if (id.ToString("N").StartsWith(other, StringComparison.Ordinal))
        {
            other = "0001";
        }

        var (code, _, error) = await RunAsync("job", other);

        Assert.Equal(1, code);
        Assert.Contains("No job starts with", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetryPutsAFailedJobBackInTheQueue()
    {
        var id = await JobAsync("alpha.pdf");
        await _h.Queue.Store.FailAsync(id, "boom", CancellationToken.None);

        var (code, output, _) = await RunAsync("retry", id.ToString("N")[..8]);

        Assert.Equal(0, code);
        Assert.Contains("alpha.pdf", output, StringComparison.Ordinal);
        Assert.Equal(JobState.Pending, (await _h.GetAsync(id)).State);
    }

    [Fact]
    public async Task RetryRefusesAJobThatIsNotFinished()
    {
        var id = await JobAsync("alpha.pdf");

        var (code, _, error) = await RunAsync("retry", id.ToString());

        Assert.Equal(1, code);
        Assert.Contains("failed, stalled or cancelled", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelCancelsAJobThatIsNotFinished()
    {
        var id = await JobAsync("alpha.pdf");

        var (code, _, _) = await RunAsync("cancel", id.ToString());

        Assert.Equal(0, code);
        Assert.Equal(JobState.Cancelled, (await _h.GetAsync(id)).State);
        Assert.Equal(1, (await RunAsync("cancel", id.ToString())).Code);
    }

    [Fact]
    public async Task ContinuePrintsTheBackPagesOfAJobWaitingForTheFlip()
    {
        var id = await JobAsync("alpha.pdf", JobState.AwaitingFlip);

        var (code, _, _) = await RunAsync("continue", id.ToString());

        Assert.Equal(0, code);
        var job = await _h.GetAsync(id);
        Assert.Equal(JobState.Pending, job.State);
        Assert.Equal(ManualDuplexPhase.Back, job.DuplexPhase);
    }

    [Fact]
    public async Task ContinueRefusesAJobThatIsNotWaiting()
    {
        var id = await JobAsync("alpha.pdf");

        var (code, _, error) = await RunAsync("continue", id.ToString());

        Assert.Equal(1, code);
        Assert.Contains("not waiting", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("status", "--bogus")]
    [InlineData("queue", "--state")]
    [InlineData("fly", "away")]
    public async Task AnUnknownCommandOrOptionShowsTheUsage(string command, string argument)
    {
        var (code, _, error) = await RunAsync(command, argument);

        Assert.Equal(2, code);
        Assert.Contains("Usage:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryStateHasItsNameAndTheSameNameAsTheDatabase()
    {
        foreach (var state in Enum.GetValues<JobState>())
        {
            Assert.Contains(state, JobStates.All);
            Assert.Equal(JobStateNames.ToDatabase(state), JobStates.Name(state));
            Assert.True(JobStates.TryParse(JobStates.Name(state).ToUpperInvariant(), out var parsed));
            Assert.Equal(state, parsed);
        }

        Assert.False(JobStates.TryParse("nonsense", out _));
        Assert.False(JobStates.TryParse(null, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => JobStates.Name((JobState)99));
    }

    [Theory]
    [InlineData("user", true)]
    [InlineData("STATUS", true)]
    [InlineData("queue", true)]
    [InlineData("job", true)]
    [InlineData("retry", true)]
    [InlineData("cancel", true)]
    [InlineData("continue", true)]
    [InlineData("--help", true)]
    [InlineData("version", true)]
    [InlineData("--urls", false)]
    [InlineData("anything", false)]
    public void TheHostRunsACommandOnlyForTheCommandNames(string argument, bool expected) =>
        Assert.Equal(expected, CommandHost.Handles(argument));

    [Fact]
    public void TheVersionAndTheHelpAreAvailableWithoutAQueue()
    {
        Assert.NotEmpty(CommandHost.Version());
        Assert.DoesNotContain('+', CommandHost.Version());
        Assert.Contains("status", CommandHost.HelpText(), StringComparison.Ordinal);
        Assert.Contains("user <command>", CommandHost.HelpText(), StringComparison.Ordinal);
    }
}
