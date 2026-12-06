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
    public void TodayIso_uses_india_standard_time(string utcInstant, string expected)
    {
        var instant = DateTimeOffset.Parse(utcInstant, System.Globalization.CultureInfo.InvariantCulture);
        var clock = new SchoolClock(() => instant);

        Assert.Equal(expected, clock.TodayIso());
        Assert.Equal(expected, SchoolClock.ToIsoDate(instant));
        Assert.Equal(expected, clock.Today.ToString("yyyy-MM-dd"));
        Assert.Equal(TimeSpan.FromHours(5.5), clock.Now.Offset);
    }

    [Fact]
    public void System_clock_matches_utc_now_shifted_to_ist()
    {
        var expected = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(5.5));
        var actual = SchoolClock.System.Now;
        Assert.True((actual - expected).Duration() < TimeSpan.FromMinutes(1));
        Assert.Equal(SchoolClock.System.TodayIso(), FeeBalance.Today());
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

    [Fact]
    public void Money_round_keeps_null()
    {
        Assert.Null(Money.Round((decimal?)null));
        Assert.Equal(1.23m, Money.Round((decimal?)1.225m));
    }
}
