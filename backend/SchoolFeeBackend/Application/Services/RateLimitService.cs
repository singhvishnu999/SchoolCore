using System.Collections.Concurrent;

namespace SchoolFeeBackend.Application.Services;

public sealed class RateLimitService
{
    private static readonly ConcurrentDictionary<string, (DateTime WindowStart, int Requests)> Buckets = new();
    private readonly TimeSpan _window = TimeSpan.FromMinutes(10);
    private readonly int _maxRequests = 10;

    public bool IsAllowed(string key)
    {
        var now = DateTime.UtcNow;
        var bucketKey = $"{key}:{now:yyyyMMddHHmm}";
        var entry = Buckets.AddOrUpdate(
            bucketKey,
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
}
