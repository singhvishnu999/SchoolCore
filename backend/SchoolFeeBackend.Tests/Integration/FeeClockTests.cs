using System.Net;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Business dates follow India Standard Time: 00:00-05:30 IST is already "today", not yesterday (UTC).</summary>
[Collection(ApiCollection.Name)]
public class FeeClockTests
{
    private readonly ApiFactory _factory;

    public FeeClockTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Charge_due_today_in_ist_counts_as_due_after_ist_midnight()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 777, "2030-03-05");

        FeeStatus beforeMidnight, afterMidnight;
        using (_factory.FreezeClock(Ist(2030, 3, 4, 23, 30)))
        {
            beforeMidnight = await GetFeeStatusAsync(_factory.Admin, studentId);
        }

        // 00:30 IST on 5 March is still 4 March in UTC (19:00Z).
        var justAfterMidnightIst = Ist(2030, 3, 5, 0, 30);
        Assert.Equal(new DateOnly(2030, 3, 4), DateOnly.FromDateTime(justAfterMidnightIst.UtcDateTime));
        using (_factory.FreezeClock(justAfterMidnightIst))
        {
            afterMidnight = await GetFeeStatusAsync(_factory.Admin, studentId);

            // Defaulters use the same clock.
            var defaulters = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/defaulters"));
            var row = Assert.Single(defaulters.EnumerateArray(), d => d.GetProperty("studentId").GetString() == studentId);
            Assert.Equal(afterMidnight.Balance, row.GetProperty("balance").GetDecimal());
        }

        Assert.Equal(777m, afterMidnight.TotalDue - beforeMidnight.TotalDue);
        Assert.Equal(777m, afterMidnight.Balance - beforeMidnight.Balance);
    }

    [Fact]
    public async Task Payment_date_is_the_ist_date()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 300, "2020-01-01");

        using (_factory.FreezeClock(Ist(2030, 3, 5, 0, 30)))
        {
            var payment = await CreatePaymentAsync(_factory.Admin, studentId, 100);
            Assert.Equal("2030-03-05", payment.GetProperty("paymentDate").GetString());
        }

        using (_factory.FreezeClock(Ist(2030, 3, 5, 23, 59)))
        {
            var payment = await CreatePaymentAsync(_factory.Admin, studentId, 50);
            Assert.Equal("2030-03-05", payment.GetProperty("paymentDate").GetString());
        }
    }

    [Fact]
    public async Task Unfrozen_clock_reports_todays_ist_date()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 300, "2020-01-01");
        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 10);
        var date = payment.GetProperty("paymentDate").GetString();
        // Allow for the test straddling IST midnight.
        Assert.Contains(date, new[] { Today(), SchoolFeeBackend.Application.Services.IsoDate.ToText(SchoolFeeBackend.Application.Services.SchoolClock.ToBusinessDate(DateTimeOffset.UtcNow.AddMinutes(-1))) });
    }
}
