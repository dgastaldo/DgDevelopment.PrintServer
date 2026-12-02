using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrintServer.Core.Accounts;
using PrintServer.Core.Https;
using PrintServer.Core.Notifications;
using PrintServer.Core.Printing;
using PrintServer.Core.Queue;

namespace PrintServer.Notifications;

/// <summary>Where the service looks: the queue, the printers, the users and the configuration (for the place of the certificate).</summary>
public sealed record NotificationSources(IJobStore Jobs, IPrinterBackend Backend, IUserStore Users, IConfiguration Configuration);

/// <summary>Looks at the queue, the printers and the certificate now and then and tells the administrator what is new.</summary>
public sealed partial class NotificationService(
    IOptions<NotificationOptions> options,
    NotificationSources sources,
    INotificationLog log,
    NotificationDispatcher dispatcher,
    TimeProvider time,
    ILogger<NotificationService> logger)
{
    private readonly IJobStore jobs = sources.Jobs;
    private readonly IPrinterBackend backend = sources.Backend;
    private readonly IUserStore users = sources.Users;
    private readonly IConfiguration configuration = sources.Configuration;

    private const int GiveUpAfter = 5;
    private const int Window = 50;
    private static readonly TimeSpan Keep = TimeSpan.FromDays(60);

    private readonly NotificationDetector _detector = new(options.Value);
    private readonly Dictionary<string, int> _attempts = new(StringComparer.Ordinal);
    private DateTimeOffset _prunedAt = DateTimeOffset.MinValue;

    /// <summary>Rounds until the service stops.</summary>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, settings.CheckEverySeconds)));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is DbUpdateException or SqliteException or InvalidOperationException or IOException)
            {
                LogFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>One round: look, decide, send what is new. Public so that the tests can run it without waiting.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var snapshot = await TakeSnapshotAsync(now, ct).ConfigureAwait(false);
        var sent = 0;
        foreach (var notification in _detector.Detect(snapshot))
        {
            if (await log.WasSentAsync(notification.Key, ct).ConfigureAwait(false))
            {
                continue;
            }

            if (await DeliverAsync(notification, now, ct).ConfigureAwait(false))
            {
                sent++;
            }
        }

        if (now - _prunedAt > TimeSpan.FromDays(1))
        {
            await log.PruneAsync(now - Keep, ct).ConfigureAwait(false);
            _prunedAt = now;
        }

        return sent;
    }

    private async Task<bool> DeliverAsync(NotificationEvent notification, DateTimeOffset now, CancellationToken ct)
    {
        var results = await dispatcher.SendAsync(notification, ct).ConfigureAwait(false);
        if (results.Any(result => result.Succeeded))
        {
            await log.MarkSentAsync(notification.Key, now, ct).ConfigureAwait(false);
            _attempts.Remove(notification.Key);
            return true;
        }

        var attempts = _attempts.GetValueOrDefault(notification.Key) + 1;
        _attempts[notification.Key] = attempts;
        if (attempts >= GiveUpAfter)
        {
            LogGaveUp(notification.Key);
            await log.MarkSentAsync(notification.Key, now, ct).ConfigureAwait(false);
            _attempts.Remove(notification.Key);
        }

        return false;
    }

    private async Task<NotificationSnapshot> TakeSnapshotAsync(DateTimeOffset now, CancellationToken ct)
    {
        var settings = options.Value;
        var failed = settings.IsEnabled(NotificationKinds.JobFailed) ? await RecentAsync(JobState.Failed, ct).ConfigureAwait(false) : [];
        var stalled = settings.IsEnabled(NotificationKinds.JobStalled) ? await RecentAsync(JobState.Stalled, ct).ConfigureAwait(false) : [];
        var flipping = settings.IsEnabled(NotificationKinds.AwaitingFlip) ? await RecentAsync(JobState.AwaitingFlip, ct).ConfigureAwait(false) : [];
        var completed = settings.IsEnabled(NotificationKinds.JobCompleted) ? await RecentAsync(JobState.Completed, ct).ConfigureAwait(false) : [];
        var printers = settings.IsEnabled(NotificationKinds.PrinterProblem) ? await PrintersAsync(ct).ConfigureAwait(false) : null;
        var certificate = settings.IsEnabled(NotificationKinds.HttpsCertificate) ? HttpsCertificate.Read(CertificatePath()) : null;
        var locked = settings.IsEnabled(NotificationKinds.LoginLocked) ? await users.ListAsync(ct).ConfigureAwait(false) : [];
        return new NotificationSnapshot(now, failed, stalled, flipping, completed, printers, certificate, locked);
    }

    private async Task<IReadOnlyList<Job>> RecentAsync(JobState state, CancellationToken ct) =>
        (await jobs.QueryAsync(new JobQuery(state), 0, Window, ct).ConfigureAwait(false)).Items;

    private async Task<IReadOnlyList<PrinterInfo>?> PrintersAsync(CancellationToken ct)
    {
        try
        {
            return await backend.ListPrintersAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            LogPrintersFailed(ex);
            return null;
        }
    }

    private string CertificatePath() =>
        string.IsNullOrWhiteSpace(configuration[HttpsCertificate.ConfigurationKey]) ? HttpsCertificate.DefaultPath() : configuration[HttpsCertificate.ConfigurationKey]!;

    [LoggerMessage(Level = LogLevel.Error, Message = "A round of notifications failed.")]
    private partial void LogFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The printers could not be read to look for problems.")]
    private partial void LogPrintersFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The notification '{Key}' could not be delivered after several attempts: it is dropped.")]
    private partial void LogGaveUp(string key);
}
