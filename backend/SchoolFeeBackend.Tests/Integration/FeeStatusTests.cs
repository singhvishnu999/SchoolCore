using System.Net;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>A year of charges is generated up front; fee status and dashboards must only count what is already due.</summary>
[Collection(ApiCollection.Name)]
public class FeeStatusTests
{
    private readonly ApiFactory _factory;

    public FeeStatusTests(ApiFactory factory) => _factory = factory;

    private static decimal DueToDate(Ledger ledger)
        => ledger.ActiveCharges.Where(c => string.CompareOrdinal(c.DueDate, Today()) <= 0).Sum(c => c.Amount);

    [Fact]
    public async Task New_student_gets_a_years_charges_and_fee_status_counts_only_due_ones()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        // Deterministic past and future charges regardless of when the suite runs.
        await AddChargeAsync(_factory.Admin, studentId, 250, "2020-06-01");
        await AddChargeAsync(_factory.Admin, studentId, 999, "2099-12-31");

        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var tuition = ledger.Charges.Count(c => c.Amount == 500m);
        Assert.True(tuition >= 12, $"expected 12 monthly tuition charges, got {tuition}");

        var expectedDue = DueToDate(ledger);
        var status = await GetFeeStatusAsync(_factory.Admin, studentId);

        Assert.Equal(expectedDue, status.TotalDue);
        Assert.Equal(expectedDue, status.Balance);
        Assert.Equal(0m, status.TotalPaid);
        Assert.True(status.TotalDue < ledger.ActiveCharges.Sum(c => c.Amount), "future charges must be excluded");
        Assert.True(status.TotalDue >= 250m);
    }

    [Fact]
    public async Task Advance_payment_on_future_charges_does_not_hide_arrears()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var due = DueToDate(ledger);
        var future = ledger.ActiveCharges.Where(c => string.CompareOrdinal(c.DueDate, Today()) > 0).Sum(c => c.Amount);

        // Pay off everything currently due plus part of the upcoming months.
        var advance = Math.Min(future, 300m);
        await CreatePaymentAsync(_factory.Admin, studentId, due + advance);

        var status = await GetFeeStatusAsync(_factory.Admin, studentId);
        Assert.Equal(due, status.TotalDue);
        Assert.Equal(0m, status.Balance);
        Assert.Equal(due, status.TotalPaid); // the advance is not counted as paid-to-date

        // A new overdue charge is reported in full even though money sits on upcoming months.
        await AddChargeAsync(_factory.Admin, studentId, 400, "2021-01-01");
        var afterNewArrear = await GetFeeStatusAsync(_factory.Admin, studentId);
        Assert.Equal(400m, afterNewArrear.Balance);
        Assert.Equal(due + 400m, afterNewArrear.TotalDue);
    }

    [Fact]
    public async Task Executive_dashboard_counts_only_due_charges()
    {
        var before = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/executive"));

        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 250, "2020-06-01");
        await AddChargeAsync(_factory.Admin, studentId, 999, "2099-12-31");
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var expectedDueDelta = DueToDate(ledger);

        var response = await _factory.Admin.GetAsync("/api/dashboards/executive");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var after = await ReadJsonAsync(response);

        Assert.Equal(expectedDueDelta, after.GetProperty("totalDue").GetDecimal() - before.GetProperty("totalDue").GetDecimal());
        Assert.Equal(expectedDueDelta, after.GetProperty("totalBalance").GetDecimal() - before.GetProperty("totalBalance").GetDecimal());
        Assert.Equal(1, after.GetProperty("studentCount").GetInt32() - before.GetProperty("studentCount").GetInt32());

        // Paying reduces the outstanding balance by the amount applied to due charges.
        var payment = Math.Min(expectedDueDelta, 500m);
        await CreatePaymentAsync(_factory.Admin, studentId, payment);
        var afterPayment = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/executive"));
        Assert.Equal(payment, after.GetProperty("totalBalance").GetDecimal() - afterPayment.GetProperty("totalBalance").GetDecimal());
        Assert.Equal(payment, afterPayment.GetProperty("totalCollected").GetDecimal() - after.GetProperty("totalCollected").GetDecimal());
    }

    [Fact]
    public async Task Defaulters_list_uses_due_to_date_balance()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 250, "2020-06-01");
        await AddChargeAsync(_factory.Admin, studentId, 999, "2099-12-31");
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var expected = DueToDate(ledger);

        var defaulters = await ReadJsonAsync(await _factory.Staff.GetAsync("/api/dashboards/defaulters"));
        var row = Assert.Single(defaulters.EnumerateArray(), d => d.GetProperty("studentId").GetString() == studentId);
        Assert.Equal(expected, row.GetProperty("balance").GetDecimal());

        // Once everything due is paid, the student drops off the list even though future charges remain unpaid.
        await CreatePaymentAsync(_factory.Admin, studentId, expected);

        var after = await ReadJsonAsync(await _factory.Staff.GetAsync("/api/dashboards/defaulters"));
        Assert.DoesNotContain(after.EnumerateArray(), d => d.GetProperty("studentId").GetString() == studentId);
    }

    [Fact]
    public async Task Seeded_school_dashboard_loads_for_all_roles()
    {
        foreach (var client in new[] { _factory.SuperAdmin, _factory.Admin, _factory.Staff })
        {
            var response = await client.GetAsync("/api/dashboards/executive");
            await AssertStatusAsync(response, HttpStatusCode.OK);
            var body = await ReadJsonAsync(response);
            Assert.True(body.GetProperty("studentCount").GetInt32() >= 60);
            Assert.True(body.GetProperty("totalBalance").GetDecimal() <= body.GetProperty("totalDue").GetDecimal());
        }
    }
}
