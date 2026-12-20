using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Tests.Unit;

public class ClockTests
{
    [Theory]
    // 00:00-05:30 IST is still the previous day in UTC; the business date must be the IST one.
    [InlineData("2026-03-04T18:29:59Z", "2026-03-04")] // 23:59:59 IST
    [InlineData("2026-03-04T18:30:00Z", "2026-03-05")] // 00:00 IST
    [InlineData("2026-03-04T23:59:59Z", "2026-03-05")] // 05:29:59 IST, UTC date still the 4th
    [InlineData("2026-03-05T00:00:00Z", "2026-03-05")]
    [InlineData("2026-12-31T18:30:00Z", "2027-01-01")] // year boundary
    public void Today_uses_india_standard_time(string utcInstant, string expected)
    {
        var instant = DateTimeOffset.Parse(utcInstant, System.Globalization.CultureInfo.InvariantCulture);
        var clock = new SchoolClock(() => instant);
        var expectedDate = DateOnly.ParseExact(expected, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expectedDate, clock.Today);
        Assert.Equal(expectedDate, SchoolClock.ToBusinessDate(instant));
        Assert.Equal(expected, IsoDate.ToText(clock.Today));
        Assert.Equal(TimeSpan.FromHours(5.5), clock.Now.Offset);
    }

    [Fact]
    public void System_clock_matches_utc_now_shifted_to_ist()
    {
        var expected = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(5.5));
        var actual = SchoolClock.System.Now;
        Assert.True((actual - expected).Duration() < TimeSpan.FromMinutes(1));
        Assert.Equal(SchoolClock.System.Today, FeeBalance.Today());
    }

    [Theory]
    [InlineData("100.005", "100.01")]
    [InlineData("100.004", "100.00")]
    [InlineData("0.005", "0.01")]
    [InlineData("0.004", "0")]
    [InlineData("-2.345", "-2.35")] // away from zero
    [InlineData("12.3", "12.3")]
    public void Money_rounds_to_paise_half_away_from_zero(string input, string expected)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(decimal.Parse(expected, inv), Money.Round(decimal.Parse(input, inv)));
    }

    [Theory]
    [InlineData("2026-12-06", true)]
    [InlineData(" 2026-12-06 ", true)] // surrounding whitespace is ignored
    [InlineData("2024-02-29", true)]   // leap day
    [InlineData("2026-02-29", false)]  // not a leap year
    [InlineData("2026-13-01", false)]
    [InlineData("06-12-2026", false)]  // only yyyy-MM-dd is accepted
    [InlineData("12/06/2026", false)]
    [InlineData("2026-12-06T00:00:00", false)]
    [InlineData("2026-1-6", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsoDate_parses_only_yyyy_MM_dd(string? input, bool valid)
    {
        Assert.Equal(valid, IsoDate.TryParse(input, out var date));
        if (valid)
        {
            Assert.Equal(input!.Trim(), IsoDate.ToText(date));
        }
    }

    [Fact]
    public void Money_round_keeps_null()
    {
        Assert.Null(Money.Round((decimal?)null));
        Assert.Equal(1.23m, Money.Round((decimal?)1.225m));
    }
}
