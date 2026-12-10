using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Tests.Unit;

public class FeeBalanceTests
{
    private static readonly DateOnly Today = new(2026, 12, 6);

    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static StudentCharge Charge(string id, decimal amount, string dueDate) => new()
    {
        Id = id,
        SchoolId = "s",
        StudentId = "stu",
        ChargeTypeId = "ct",
        ChargeTypeName = "Tuition",
        Amount = amount,
        DueDate = D(dueDate),
        AcademicYear = "2026-27",
    };

    [Theory]
    [InlineData("2026-12-06", true)]   // due today
    [InlineData("2026-12-05", true)]
    [InlineData("2025-01-01", true)]
    [InlineData("2026-12-07", false)]  // tomorrow
    [InlineData("2027-03-05", false)]
    [InlineData("2027-01-01", false)]  // next calendar year
    public void IsDueBy_compares_dates(string dueDate, bool expected)
        => Assert.Equal(expected, FeeBalance.IsDueBy(D(dueDate), Today));

    [Fact]
    public void IsDueBy_compares_real_dates_across_a_year_boundary()
    {
        // As text "2027-01-05" > "2026-12-31" happened to sort right; as dates it is the calendar that decides.
        Assert.True(FeeBalance.IsDueBy(new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 1)));
        Assert.False(FeeBalance.IsDueBy(new DateOnly(2027, 1, 5), new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public void DueToDate_excludes_future_charges()
    {
        var charges = new[]
        {
            Charge("a", 500, "2026-11-05"),
            Charge("b", 500, "2026-12-05"),
            Charge("c", 500, "2027-01-05"),
            Charge("d", 500, "2027-02-05"),
        };

        var (due, balance) = FeeBalance.DueToDate(charges, new Dictionary<string, decimal>(), Today);

        Assert.Equal(1000m, due);
        Assert.Equal(1000m, balance);
    }

    [Fact]
    public void DueToDate_per_charge_balance_never_goes_negative()
    {
        var charges = new[] { Charge("a", 500, "2026-10-05"), Charge("b", 500, "2026-11-05") };
        // Over-allocation on "a" (e.g. legacy data) must not offset what is still owed on "b".
        var applied = new Dictionary<string, decimal> { ["a"] = 800 };

        var (due, balance) = FeeBalance.DueToDate(charges, applied, Today);

        Assert.Equal(1000m, due);
        Assert.Equal(500m, balance);
    }

    [Fact]
    public void DueToDate_advance_allocation_does_not_hide_arrears()
    {
        var charges = new[]
        {
            Charge("past", 500, "2026-11-05"),
            Charge("future1", 500, "2027-01-05"),
            Charge("future2", 500, "2027-02-05"),
        };
        // 1000 paid in advance against upcoming months; the overdue November charge is still unpaid.
        var applied = new Dictionary<string, decimal> { ["future1"] = 500, ["future2"] = 500 };

        var (due, balance) = FeeBalance.DueToDate(charges, applied, Today);

        Assert.Equal(500m, due);
        Assert.Equal(500m, balance);
    }

    [Fact]
    public void DueToDate_partial_payment_reduces_balance()
    {
        var charges = new[] { Charge("a", 500, "2026-10-05"), Charge("b", 500, "2026-11-05") };
        var applied = new Dictionary<string, decimal> { ["a"] = 500, ["b"] = 200 };

        var (due, balance) = FeeBalance.DueToDate(charges, applied, Today);

        Assert.Equal(1000m, due);
        Assert.Equal(300m, balance);
    }
}
