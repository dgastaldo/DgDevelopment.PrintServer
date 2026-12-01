namespace PrintServer.Core.Queue;

public static class JobStates
{
    public static IReadOnlyList<JobState> All { get; } =
    [
        JobState.Pending,
        JobState.Converting,
        JobState.Printing,
        JobState.AwaitingFlip,
        JobState.Completed,
        JobState.Failed,
        JobState.Stalled,
        JobState.Cancelled,
    ];

    public static bool IsActive(JobState state) => state is JobState.Pending or JobState.Converting or JobState.Printing or JobState.AwaitingFlip;

    public static string Name(JobState state) => state switch
    {
        JobState.Pending => "pending",
        JobState.Converting => "converting",
        JobState.Printing => "printing",
        JobState.AwaitingFlip => "awaiting-flip",
        JobState.Completed => "completed",
        JobState.Failed => "failed",
        JobState.Stalled => "stalled",
        JobState.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown job state."),
    };

    public static bool TryParse(string? text, out JobState state)
    {
        var match = All
            .Where(candidate => string.Equals(Name(candidate), text?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Cast<JobState?>()
            .FirstOrDefault();
        state = match ?? default;
        return match is not null;
    }
}
