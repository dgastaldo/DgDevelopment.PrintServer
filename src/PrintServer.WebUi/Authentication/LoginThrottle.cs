using System.Collections.Concurrent;

namespace PrintServer.WebUi.Authentication;

public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 20;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset Since)> _attempts = new(StringComparer.Ordinal);

    public bool IsBlocked(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return _attempts.TryGetValue(key, out var entry) && time.GetUtcNow() - entry.Since < Window && entry.Failures >= MaxFailures;
    }

    public void RecordFailure(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var now = time.GetUtcNow();
        _attempts.AddOrUpdate(
            key,
            _ => (1, now),
            (_, entry) => now - entry.Since >= Window ? (1, now) : (entry.Failures + 1, entry.Since));
    }

    public void Reset(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        _attempts.TryRemove(key, out _);
    }
}
