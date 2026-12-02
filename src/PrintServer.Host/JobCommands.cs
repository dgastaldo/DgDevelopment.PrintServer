using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrintServer.Core.Https;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;
using PrintServer.Queue;

namespace PrintServer.Host;

internal sealed record JobCommandServices(
    IJobStore Store,
    JobAdministrator Administrator,
    Func<CancellationToken, Task<IReadOnlyList<PrinterInfo>>> Printers,
    Func<HttpsCertificateStatus?>? Certificate = null,
    TimeProvider? Time = null);

internal static class JobCommands
{
    public const string Usage = """
        Usage: PrintServer.Host <command>
          status [--json]                                  jobs per state and the printers
          queue [--state <state>] [--search <text>] [--limit <n>] [--json]
          job <id> [--json]                                every detail of a job
          retry <id>                                       put a failed, stalled or cancelled job back in the queue
          cancel <id>                                      cancel a job that is not finished
          continue <id>                                    print the back pages after the paper was flipped
          user <command>                                   manage the users (see 'user')
          version, help
        An id can be the first characters of the identifier (at least 4).
        """;

    public const int DefaultLimit = 25;

    public const int MaxLimit = 200;

    private const int MinimumPrefix = 4;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static async Task<int> RunAsync(string command, string[] args, JobCommandServices services, TextWriter output, TextWriter error, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var parsed = Options.Parse(args);
        if (parsed.Error is not null)
        {
            await error.WriteLineAsync(parsed.Error).ConfigureAwait(false);
            return 2;
        }

        switch (command.ToUpperInvariant())
        {
            case "STATUS":
                return await StatusAsync(services, parsed, output, ct).ConfigureAwait(false);
            case "QUEUE":
                return await QueueAsync(services, parsed, output, error, ct).ConfigureAwait(false);
            case "JOB":
                return await JobAsync(services, parsed, output, error, ct).ConfigureAwait(false);
            case "RETRY":
                return await ActAsync(services, parsed, output, error, (admin, id) => admin.RetryAsync(id, ct), ct).ConfigureAwait(false);
            case "CANCEL":
                return await ActAsync(services, parsed, output, error, (admin, id) => admin.CancelAsync(id, ct), ct).ConfigureAwait(false);
            case "CONTINUE":
                return await ActAsync(services, parsed, output, error, (admin, id) => admin.ContinueAsync(id, ct), ct).ConfigureAwait(false);
            default:
                await error.WriteLineAsync(Usage).ConfigureAwait(false);
                return 2;
        }
    }

    private static async Task<int> StatusAsync(JobCommandServices services, Options options, TextWriter output, CancellationToken ct)
    {
        var counts = await services.Store.CountByStateAsync(ct).ConfigureAwait(false);
        var (printers, problem) = await ReadPrintersAsync(services, ct).ConfigureAwait(false);
        var certificate = services.Certificate?.Invoke();
        var now = (services.Time ?? TimeProvider.System).GetUtcNow();

        if (options.WantsJson)
        {
            var document = new
            {
                jobs = JobStates.All.ToDictionary(state => JobStates.Name(state), state => counts.GetValueOrDefault(state)),
                printers = printers.Select(printer => new
                {
                    name = printer.Name,
                    isDefault = printer.IsDefault,
                    availability = printer.Availability.ToString(),
                    issues = printer.Issues.ToString(),
                    duplex = printer.Duplex.ToString(),
                }),
                printersError = problem,
                httpsCertificate = certificate is null ? null : new { expiresAt = certificate.NotAfter, daysLeft = certificate.DaysLeft(now), expired = certificate.IsExpired(now) },
            };
            await output.WriteLineAsync(JsonSerializer.Serialize(document, Json)).ConfigureAwait(false);
            return 0;
        }

        await output.WriteLineAsync("Jobs").ConfigureAwait(false);
        foreach (var state in JobStates.All)
        {
            await output.WriteLineAsync($"  {JobStates.Name(state),-14}{counts.GetValueOrDefault(state)}").ConfigureAwait(false);
        }

        await output.WriteLineAsync("Printers").ConfigureAwait(false);
        if (problem is not null)
        {
            await output.WriteLineAsync($"  unavailable: {problem}").ConfigureAwait(false);
        }
        else if (printers.Count == 0)
        {
            await output.WriteLineAsync("  none").ConfigureAwait(false);
        }

        foreach (var printer in printers)
        {
            var issues = printer.Issues == PrinterIssues.None ? string.Empty : $", problems: {printer.Issues}";
            await output.WriteLineAsync($"  {printer.Name}{(printer.IsDefault ? " (default)" : string.Empty)}: {printer.Availability}, duplex: {Describe(printer.Duplex)}{issues}").ConfigureAwait(false);
        }

        await WriteCertificateAsync(certificate, now, output).ConfigureAwait(false);
        return 0;
    }

    private static async Task WriteCertificateAsync(HttpsCertificateStatus? certificate, DateTimeOffset now, TextWriter output)
    {
        if (certificate is null)
        {
            return;
        }

        await output.WriteLineAsync("HTTPS certificate").ConfigureAwait(false);
        await output.WriteLineAsync("  " + DescribeCertificate(certificate, now)).ConfigureAwait(false);
    }

    private static string DescribeCertificate(HttpsCertificateStatus certificate, DateTimeOffset now)
    {
        var ends = certificate.NotAfter.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (certificate.IsExpired(now))
        {
            return $"EXPIRED on {ends}: run 'printserver https renew'";
        }

        if (certificate.EndsSoon(now))
        {
            return $"ends on {ends} ({certificate.DaysLeft(now)} days): the renewal did not work, check 'printserver https status'";
        }

        return $"valid until {ends} ({certificate.DaysLeft(now)} days)";
    }

    private static async Task<int> QueueAsync(JobCommandServices services, Options options, TextWriter output, TextWriter error, CancellationToken ct)
    {
        JobState? state = null;
        if (options.Values.TryGetValue("state", out var stateText))
        {
            if (!JobStates.TryParse(stateText, out var parsedState))
            {
                await error.WriteLineAsync($"Unknown state '{stateText}'. The states are: {string.Join(", ", JobStates.All.Select(JobStates.Name))}.").ConfigureAwait(false);
                return 2;
            }

            state = parsedState;
        }

        var limit = DefaultLimit;
        if (options.Values.TryGetValue("limit", out var limitText)
            && (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > MaxLimit))
        {
            await error.WriteLineAsync($"The limit must be a number from 1 to {MaxLimit}.").ConfigureAwait(false);
            return 2;
        }

        options.Values.TryGetValue("search", out var search);
        var page = await services.Store.QueryAsync(new JobQuery(state, search), 0, limit, ct).ConfigureAwait(false);

        if (options.WantsJson)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(new { total = page.Total, jobs = page.Items }, Json)).ConfigureAwait(false);
            return 0;
        }

        foreach (var job in page.Items)
        {
            var printer = job.PrinterName ?? "default";
            await output.WriteLineAsync($"{Short(job.Id)}  {JobStates.Name(job.State),-13}  {job.CreatedAt:yyyy-MM-dd HH:mm}  {printer}  {job.FileName}").ConfigureAwait(false);
        }

        await output.WriteLineAsync(page.Total == 0 ? "No jobs." : $"{page.Items.Count} of {page.Total} jobs.").ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> JobAsync(JobCommandServices services, Options options, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var resolved = await ResolveAsync(services.Store, options, error, ct).ConfigureAwait(false);
        if (resolved is null)
        {
            return options.Positional.Count != 1 ? 2 : 1;
        }

        if (options.WantsJson)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(resolved, Json)).ConfigureAwait(false);
            return 0;
        }

        var job = resolved;
        var lines = new (string Name, string? Value)[]
        {
            ("Id", job.Id.ToString()),
            ("File", job.FileName),
            ("State", JobStates.Name(job.State)),
            ("Printer", job.PrinterName ?? "default"),
            ("Options", $"{job.Options.Orientation}, {job.Options.Duplex}, {job.Options.Copies} {(job.Options.Copies == 1 ? "copy" : "copies")}{(job.Options.Collate ? " collated" : string.Empty)}"),
            ("Manual duplex", job.DuplexPhase == ManualDuplexPhase.None ? null : job.DuplexPhase.ToString()),
            ("Attempts", job.Attempts.ToString(CultureInfo.InvariantCulture)),
            ("Created", job.CreatedAt.ToString("u", CultureInfo.InvariantCulture)),
            ("Started", job.StartedAt?.ToString("u", CultureInfo.InvariantCulture)),
            ("Finished", job.FinishedAt?.ToString("u", CultureInfo.InvariantCulture)),
            ("Next attempt", job.NextAttemptAt?.ToString("u", CultureInfo.InvariantCulture)),
            ("Error", job.LastError),
            ("Folder", job.OriginDirectory),
            ("Document", job.DocumentPath),
        };
        foreach (var (name, value) in lines.Where(line => line.Value is not null))
        {
            await output.WriteLineAsync($"{name + ":",-15}{value}").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<int> ActAsync(
        JobCommandServices services,
        Options options,
        TextWriter output,
        TextWriter error,
        Func<JobAdministrator, Guid, Task<QueueActionResult>> action,
        CancellationToken ct)
    {
        var job = await ResolveAsync(services.Store, options, error, ct).ConfigureAwait(false);
        if (job is null)
        {
            return options.Positional.Count != 1 ? 2 : 1;
        }

        var result = await action(services.Administrator, job.Id).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            await error.WriteLineAsync(result.Message).ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"Done: {Short(job.Id)} {job.FileName}").ConfigureAwait(false);
        if (result.Message is not null)
        {
            await output.WriteLineAsync($"Warning: {result.Message}").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<Job?> ResolveAsync(IJobStore store, Options options, TextWriter error, CancellationToken ct)
    {
        if (options.Positional.Count != 1)
        {
            await error.WriteLineAsync("Give the id of one job.").ConfigureAwait(false);
            return null;
        }

        var text = options.Positional[0].Trim();
        if (Guid.TryParse(text, out var id))
        {
            var found = await store.GetAsync(id, ct).ConfigureAwait(false);
            if (found is null)
            {
                await error.WriteLineAsync($"The job {text} does not exist.").ConfigureAwait(false);
            }

            return found;
        }

        var prefix = text.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (prefix.Length < MinimumPrefix || !prefix.All(Uri.IsHexDigit))
        {
            await error.WriteLineAsync($"'{text}' is not a job id: use the identifier or its first {MinimumPrefix} or more characters.").ConfigureAwait(false);
            return null;
        }

        var matches = new List<Job>();
        var skip = 0;
        var total = int.MaxValue;
        while (skip < total)
        {
            var page = await store.QueryAsync(new JobQuery(), skip, MaxLimit, ct).ConfigureAwait(false);
            matches.AddRange(page.Items.Where(job => job.Id.ToString("N").StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
            total = page.Items.Count == 0 ? 0 : page.Total;
            skip += MaxLimit;
        }

        if (matches.Count == 1)
        {
            return matches[0];
        }

        await error.WriteLineAsync(matches.Count == 0
            ? $"No job starts with '{text}'."
            : $"More jobs start with '{text}': {string.Join(", ", matches.Select(job => Short(job.Id)))}. Add characters.").ConfigureAwait(false);
        return null;
    }

    private static async Task<(IReadOnlyList<PrinterInfo> Printers, string? Problem)> ReadPrintersAsync(JobCommandServices services, CancellationToken ct)
    {
        try
        {
            return (await services.Printers(ct).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or HttpRequestException or TimeoutException)
        {
            return ([], ex.Message);
        }
    }

    private static string Short(Guid id) => id.ToString("N")[..8];

    private static string Describe(DuplexSupport support) => support switch
    {
        DuplexSupport.Supported => "yes",
        DuplexSupport.NotSupported => "no (manual two-sided printing)",
        _ => "unknown",
    };

    private sealed record Options(bool WantsJson, Dictionary<string, string> Values, List<string> Positional, string? Error)
    {
        private static readonly HashSet<string> WithValue = new(StringComparer.Ordinal) { "state", "search", "limit" };

        public static Options Parse(string[] args)
        {
            var json = false;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var positional = new List<string>();
            var remaining = new Queue<string>(args);
            while (remaining.Count > 0)
            {
                var argument = remaining.Dequeue();
                if (!argument.StartsWith("--", StringComparison.Ordinal))
                {
                    positional.Add(argument);
                    continue;
                }

                var name = argument[2..];
                if (name == "json")
                {
                    json = true;
                }
                else if (WithValue.Contains(name) && remaining.Count > 0)
                {
                    values[name] = remaining.Dequeue();
                }
                else
                {
                    return new Options(false, values, positional, $"Unknown or incomplete option '{argument}'.\n{Usage}");
                }
            }

            return new Options(json, values, positional, null);
        }
    }
}
