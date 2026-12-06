using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Tests.Unit;

public class FeeBalanceTests
{
    private const string Today = "2026-12-06";

    private static StudentCharge Charge(string id, decimal amount, string? dueDate) => new()
    {
        Id = id,
        SchoolId = "s",
        StudentId = "stu",
        ChargeTypeId = "ct",
        ChargeTypeName = "Tuition",
        Amount = amount,
        DueDate = dueDate!,
        AcademicYear = "2026-27",
    };

    [Theory]
    [InlineData("2026-12-06", true)]   // due today
    [InlineData("2026-12-05", true)]
    [InlineData("2025-01-01", true)]
    [InlineData("2026-12-07", false)]  // tomorrow
    [InlineData("2027-03-05", false)]
    [InlineData("2026-12-06T23:59:59", true)] // ISO prefix with time
    [InlineData("2026-12-07T00:00:00", false)]
    public void IsDueBy_compares_iso_dates(string dueDate, bool expected)
        => Assert.Equal(expected, FeeBalance.IsDueBy(dueDate, Today));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a date")]
    [InlineData("31/31/2026")]
    public void IsDueBy_treats_missing_or_malformed_due_date_as_due(string? dueDate)
        => Assert.True(FeeBalance.IsDueBy(dueDate, Today));

    [Fact]
    public void IsDueBy_parses_non_iso_dates()
    {
        var past = new DateTime(2026, 1, 15).ToString("d");
        var future = new DateTime(2027, 6, 15).ToString("d");
        Assert.True(FeeBalance.IsDueBy(past, Today));
        Assert.False(FeeBalance.IsDueBy(future, Today));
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
    public void DueToDate_counts_malformed_due_date_as_due()
    {
        var charges = new[] { Charge("a", 300, null), Charge("b", 200, "garbage"), Charge("c", 100, "2099-01-01") };

        var (due, balance) = FeeBalance.DueToDate(charges, new Dictionary<string, decimal>(), Today);

        Assert.Equal(500m, due);
        Assert.Equal(500m, balance);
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
