using System.Globalization;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// The school's business clock: India Standard Time (UTC+05:30, no daylight saving). Every "today" used for business
/// dates (fee status, dashboards, defaulters, payment dates, charge generation) comes from here, so 00:00-05:30 IST is
/// not treated as the previous day. A fixed offset is used instead of a TimeZoneInfo id, whose name differs between
/// Windows and Linux. Audit timestamps stay in UTC and do not use this clock.
/// Services take it as an optional constructor dependency: production uses <see cref="System"/>, tests register an
/// instance with a controllable time source.
/// </summary>
public class SchoolClock
{
    public static readonly TimeSpan IndiaOffset = new(5, 30, 0);

    public static SchoolClock System { get; } = new(() => DateTimeOffset.UtcNow);

    private readonly Func<DateTimeOffset> _utcNow;

    public SchoolClock(Func<DateTimeOffset> utcNow)
    {
        _utcNow = utcNow;
    }

    /// <summary>Current time in IST.</summary>
    public DateTimeOffset Now => _utcNow().ToOffset(IndiaOffset);

    /// <summary>Today's IST calendar date (time 00:00, kind Unspecified).</summary>
    public DateTime Today => Now.Date;

    /// <summary>Today's IST calendar date as yyyy-MM-dd, the format due dates and payment dates are stored in.</summary>
    public string TodayIso() => ToIsoDate(_utcNow());

    /// <summary>The IST calendar date of an instant, as yyyy-MM-dd.</summary>
    public static string ToIsoDate(DateTimeOffset instant)
        => instant.ToOffset(IndiaOffset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
