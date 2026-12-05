using System.Collections.Concurrent;

namespace SchoolFeeBackend.Application.Services;

public sealed class RateLimitService
{
    private static readonly ConcurrentDictionary<string, (DateTime WindowStart, int Requests)> Buckets = new();
    private static long _lastPruneTicks = DateTime.UtcNow.Ticks;
    private readonly TimeSpan _window = TimeSpan.FromMinutes(10);
    private readonly int _maxRequests = 10;

    public bool IsAllowed(string key)
    {
        var now = DateTime.UtcNow;
        PruneExpired(now);

        // One bucket per key: the window starts at the first request and resets once it has elapsed.
        var entry = Buckets.AddOrUpdate(
            key,
            _ => (now, 1),
            (_, current) =>
            {
                if (now - current.WindowStart > _window)
                {
                    return (now, 1);
                }

                return (current.WindowStart, current.Requests + 1);
            });

        return entry.Requests <= _maxRequests;
    }

    private void PruneExpired(DateTime now)
    {
        var lastPrune = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - lastPrune < _window.Ticks || Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, lastPrune) != lastPrune)
        {
            return;
        }

        foreach (var bucket in Buckets)
        {
            if (now - bucket.Value.WindowStart > _window)
            {
                Buckets.TryRemove(bucket.Key, out _);
            }
        }
    }
}
