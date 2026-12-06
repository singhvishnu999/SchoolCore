using System.Collections.Concurrent;

namespace SchoolFeeBackend.Application.Services;

public sealed class RateLimitService
{
    public const int DefaultMaxRequests = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    // Process-wide fixed windows: one bucket per key; the window starts at the first hit and resets once it has elapsed.
    private static readonly ConcurrentDictionary<string, (DateTime WindowStart, int Requests)> Buckets = new();
    private static long _lastPruneTicks = DateTime.UtcNow.Ticks;

    /// <summary>Counts this request against <paramref name="key"/> and reports whether it is within 10 requests per 10 minutes.</summary>
    public bool IsAllowed(string key) => IsAllowed(key, DefaultMaxRequests);

    /// <summary>Counts this request against <paramref name="key"/> and reports whether it is within <paramref name="maxRequests"/> per window.</summary>
    public bool IsAllowed(string key, int maxRequests) => Hit(key) <= maxRequests;

    /// <summary>
    /// True when <paramref name="key"/> already has <paramref name="maxHits"/> or more hits in the current window. Does not count
    /// a hit: pair it with <see cref="RegisterFailure"/> to limit failures only (e.g. failed logins per client IP).
    /// </summary>
    public bool IsBlocked(string key, int maxHits)
    {
        var now = DateTime.UtcNow;
        return Buckets.TryGetValue(key, out var entry) && now - entry.WindowStart <= Window && entry.Requests >= maxHits;
    }

    /// <summary>Counts one failure against <paramref name="key"/>.</summary>
    public void RegisterFailure(string key) => Hit(key);

    private static int Hit(string key)
    {
        var now = DateTime.UtcNow;
        PruneExpired(now);

        var entry = Buckets.AddOrUpdate(
            key,
            _ => (now, 1),
            (_, current) => now - current.WindowStart > Window ? (now, 1) : (current.WindowStart, current.Requests + 1));

        return entry.Requests;
    }

    private static void PruneExpired(DateTime now)
    {
        var lastPrune = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - lastPrune < Window.Ticks || Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, lastPrune) != lastPrune)
        {
            return;
        }

        foreach (var bucket in Buckets)
        {
            if (now - bucket.Value.WindowStart > Window)
            {
                Buckets.TryRemove(bucket.Key, out _);
            }
        }
    }
}
