using System.Globalization;
using PrintServer.Core.Accounts;
using PrintServer.Core.Https;
using PrintServer.Core.Notifications;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;

namespace PrintServer.Notifications;

/// <summary>What there is to look at right now.</summary>
public sealed record NotificationSnapshot(
    DateTimeOffset Now,
    IReadOnlyList<Job> Failed,
    IReadOnlyList<Job> Stalled,
    IReadOnlyList<Job> AwaitingFlip,
    IReadOnlyList<Job> Completed,
    IReadOnlyList<PrinterInfo>? Printers,
    HttpsCertificateStatus? Certificate,
    IReadOnlyList<LocalUser> Users);

/// <summary>Turns what there is to look at into the events to tell. It only decides: sending and remembering what was sent are done elsewhere.</summary>
public sealed class NotificationDetector(NotificationOptions options)
{
    private static readonly int[] CertificateDays = [1, 3, 7, 14];

    private readonly Dictionary<Guid, DateTimeOffset> _flipSince = [];
    private readonly Dictionary<string, DateTimeOffset> _problemSince = new(StringComparer.Ordinal);

    public IReadOnlyList<NotificationEvent> Detect(NotificationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var events = new List<NotificationEvent>();
        if (options.IsEnabled(NotificationKinds.JobFailed))
        {
            events.AddRange(snapshot.Failed.Select(job => Failed(job, snapshot.Now)).OfType<NotificationEvent>());
        }

        if (options.IsEnabled(NotificationKinds.JobStalled))
        {
            events.AddRange(snapshot.Stalled.Select(job => Stalled(job, snapshot.Now)).OfType<NotificationEvent>());
        }

        if (options.IsEnabled(NotificationKinds.JobCompleted))
        {
            events.AddRange(snapshot.Completed.Select(job => Completed(job, snapshot.Now)).OfType<NotificationEvent>());
        }

        events.AddRange(AwaitingFlip(snapshot));
        events.AddRange(Printers(snapshot));
        events.AddRange(Certificate(snapshot));
        events.AddRange(Locked(snapshot));
        return events;
    }

    private bool IsRecent(DateTimeOffset when, DateTimeOffset now) => now - when <= TimeSpan.FromMinutes(options.RecentMinutes);

    private string Text(string key, params object[] arguments) => NotificationTexts.Get(options.Language, key, arguments);

    private static string Printer(Job job) => job.PrinterName ?? "default-printer";

    private NotificationEvent? Failed(Job job, DateTimeOffset now)
    {
        var at = job.FinishedAt ?? job.CreatedAt;
        return IsRecent(at, now)
            ? new NotificationEvent(
                NotificationKinds.JobFailed,
                $"{NotificationKinds.JobFailed}:{job.Id:N}:{at.UtcTicks}",
                Text("failed.title", job.FileName),
                Text("failed.message", job.FileName, Printer(job), job.Attempts, job.LastError ?? Text("none")),
                at)
            : null;
    }

    private NotificationEvent? Stalled(Job job, DateTimeOffset now)
    {
        var at = job.LastBlockedAt ?? job.FinishedAt ?? job.CreatedAt;
        return IsRecent(at, now)
            ? new NotificationEvent(
                NotificationKinds.JobStalled,
                $"{NotificationKinds.JobStalled}:{job.Id:N}:{at.UtcTicks}",
                Text("stalled.title", job.FileName),
                Text("stalled.message", job.FileName, Printer(job), job.LastError ?? Text("none")),
                at)
            : null;
    }

    private NotificationEvent? Completed(Job job, DateTimeOffset now)
    {
        var at = job.FinishedAt ?? job.CreatedAt;
        return IsRecent(at, now)
            ? new NotificationEvent(
                NotificationKinds.JobCompleted,
                $"{NotificationKinds.JobCompleted}:{job.Id:N}",
                Text("completed.title", job.FileName),
                Text("completed.message", job.FileName, Printer(job)),
                at)
            : null;
    }

    private IEnumerable<NotificationEvent> AwaitingFlip(NotificationSnapshot snapshot)
    {
        var waiting = snapshot.AwaitingFlip.ToDictionary(job => job.Id);
        foreach (var gone in _flipSince.Keys.Where(id => !waiting.ContainsKey(id)).ToList())
        {
            _flipSince.Remove(gone);
        }

        if (!options.IsEnabled(NotificationKinds.AwaitingFlip))
        {
            yield break;
        }

        foreach (var job in waiting.Values)
        {
            _flipSince.TryAdd(job.Id, snapshot.Now);
            var minutes = (int)(snapshot.Now - _flipSince[job.Id]).TotalMinutes;
            if (minutes >= options.AwaitingFlipAfterMinutes)
            {
                yield return new NotificationEvent(
                    NotificationKinds.AwaitingFlip,
                    $"{NotificationKinds.AwaitingFlip}:{job.Id:N}",
                    Text("flip.title", job.FileName),
                    Text("flip.message", job.FileName, Printer(job), minutes),
                    snapshot.Now);
            }
        }
    }

    private IEnumerable<NotificationEvent> Printers(NotificationSnapshot snapshot)
    {
        if (snapshot.Printers is null)
        {
            yield break;
        }

        var current = new HashSet<string>(StringComparer.Ordinal);
        foreach (var printer in snapshot.Printers.Where(printer => printer.IsBlocked))
        {
            var problem = Describe(printer);
            var id = printer.Name + "|" + problem;
            current.Add(id);
            _problemSince.TryAdd(id, snapshot.Now);
            var minutes = (int)(snapshot.Now - _problemSince[id]).TotalMinutes;
            if (options.IsEnabled(NotificationKinds.PrinterProblem) && minutes >= options.PrinterProblemAfterMinutes)
            {
                var day = snapshot.Now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                yield return new NotificationEvent(
                    NotificationKinds.PrinterProblem,
                    $"{NotificationKinds.PrinterProblem}:{printer.Name}:{problem}:{day}",
                    Text("printer.title", printer.Name, problem),
                    Text("printer.message", printer.Name, problem, minutes),
                    snapshot.Now);
            }
        }

        foreach (var gone in _problemSince.Keys.Where(id => !current.Contains(id)).ToList())
        {
            _problemSince.Remove(gone);
        }
    }

    private string Describe(PrinterInfo printer)
    {
        var parts = new List<string>();
        if (printer.Availability == PrinterAvailability.Offline || printer.Issues.HasFlag(PrinterIssues.Offline))
        {
            parts.Add(Text("issue.offline"));
        }

        AddIssue(parts, printer.Issues, PrinterIssues.PaperOut, "issue.paper");
        AddIssue(parts, printer.Issues, PrinterIssues.TonerOut, "issue.toner");
        AddIssue(parts, printer.Issues, PrinterIssues.PaperJam, "issue.jam");
        AddIssue(parts, printer.Issues, PrinterIssues.DoorOpen, "issue.door");
        AddIssue(parts, printer.Issues, PrinterIssues.Error, "issue.error");
        return string.Join(", ", parts);
    }

    private void AddIssue(List<string> parts, PrinterIssues have, PrinterIssues flag, string key)
    {
        if (have.HasFlag(flag))
        {
            parts.Add(Text(key));
        }
    }

    private IEnumerable<NotificationEvent> Certificate(NotificationSnapshot snapshot)
    {
        var certificate = snapshot.Certificate;
        if (certificate is null || !options.IsEnabled(NotificationKinds.HttpsCertificate))
        {
            yield break;
        }

        var ends = certificate.NotAfter.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var prefix = $"{NotificationKinds.HttpsCertificate}:{certificate.NotAfter.ToUnixTimeSeconds()}";
        if (certificate.IsExpired(snapshot.Now))
        {
            yield return new NotificationEvent(
                NotificationKinds.HttpsCertificate,
                prefix + ":expired",
                Text("certificate.expired.title"),
                Text("certificate.expired.message", certificate.Subject, ends),
                snapshot.Now);
            yield break;
        }

        var days = certificate.DaysLeft(snapshot.Now);
        if (days >= HttpsCertificateStatus.WarningDays)
        {
            yield break;
        }

        var limit = CertificateDays.First(limit => days <= limit);
        yield return new NotificationEvent(
            NotificationKinds.HttpsCertificate,
            $"{prefix}:{limit}",
            Text("certificate.title", Math.Max(days, 0)),
            Text("certificate.message", certificate.Subject, ends),
            snapshot.Now);
    }

    private IEnumerable<NotificationEvent> Locked(NotificationSnapshot snapshot)
    {
        if (!options.IsEnabled(NotificationKinds.LoginLocked))
        {
            yield break;
        }

        foreach (var user in snapshot.Users.Where(user => user.LockedUntil > snapshot.Now))
        {
            var until = user.LockedUntil!.Value;
            yield return new NotificationEvent(
                NotificationKinds.LoginLocked,
                $"{NotificationKinds.LoginLocked}:{user.Id:N}:{until.UtcTicks}",
                Text("locked.title", user.Name),
                Text("locked.message", user.Name, until.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)),
                snapshot.Now);
        }
    }
}
