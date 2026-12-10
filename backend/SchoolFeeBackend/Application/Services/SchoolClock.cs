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

    /// <summary>Today's IST calendar date (the business date of due dates and payment dates).</summary>
    public DateOnly Today => ToBusinessDate(_utcNow());

    /// <summary>The IST calendar date of an instant.</summary>
    public static DateOnly ToBusinessDate(DateTimeOffset instant)
        => DateOnly.FromDateTime(instant.ToOffset(IndiaOffset).DateTime);
}
