namespace PrintServer.Core.Notifications;

/// <summary>Something worth telling the administrator. <see cref="Key"/> names the occurrence, so that the same one is never sent twice.</summary>
public sealed record NotificationEvent(string Kind, string Key, string Title, string Message, DateTimeOffset At);

public static class NotificationKinds
{
    public const string JobFailed = "job.failed";

    public const string JobStalled = "job.stalled";

    public const string AwaitingFlip = "job.awaiting-flip";

    public const string PrinterProblem = "printer.problem";

    public const string HttpsCertificate = "https.certificate";

    public const string LoginLocked = "login.locked";

    public const string JobCompleted = "job.completed";

    /// <summary>The events that are on when nothing else is said.</summary>
    public static IReadOnlyList<string> Defaults { get; } = [JobFailed, JobStalled, AwaitingFlip, PrinterProblem, HttpsCertificate];

    public static IReadOnlyList<string> All { get; } = [JobFailed, JobStalled, AwaitingFlip, PrinterProblem, HttpsCertificate, LoginLocked, JobCompleted];
}
