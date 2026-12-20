using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Due dates, charge dates and payment dates are PostgreSQL dates (DateOnly) and money is numeric(12,2). The API keeps
/// its JSON contract: dates are "yyyy-MM-dd" strings, and invalid date input is a 400.
/// </summary>
[Collection(ApiCollection.Name)]
public class DateAndMoneyTypeTests
{
    private readonly ApiFactory _factory;

    public DateAndMoneyTypeTests(ApiFactory factory) => _factory = factory;

    /// <summary>A student in a fresh school (no fee structure or charge rules), so it only has the charges a test adds.</summary>
    private async Task<(string SchoolId, string StudentId)> IsolatedStudentAsync()
    {
        var schoolId = await CreateSchoolAsync(_factory);
        var classId = await CreateClassAsync(_factory, schoolId);
        var (studentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, schoolId: schoolId);
        return (schoolId, studentId);
    }

    private async Task<string> AddChargeAsync(string studentId, decimal amount, string dueDate, string? date = null)
    {
        var response = await _factory.SuperAdmin.PostAsJsonAsync($"/api/students/{studentId}/charges", new
        {
            chargeTypeId = "ct-books",
            chargeTypeName = "Books",
            amount,
            dueDate,
            date,
        });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task Dates_are_serialized_as_yyyy_MM_dd_strings()
    {
        var (schoolId, studentId) = await IsolatedStudentAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 1, 9));

        var create = await _factory.SuperAdmin.PostAsJsonAsync($"/api/students/{studentId}/charges", new
        {
            chargeTypeId = "ct-books",
            chargeTypeName = "Books",
            amount = 400,
            dueDate = "2027-01-05",
            date = "2027-01-02",
        });
        await AssertStatusAsync(create, HttpStatusCode.Created);
        var createText = await create.Content.ReadAsStringAsync();
        Assert.Contains("\"dueDate\":\"2027-01-05\"", createText);
        Assert.Contains("\"date\":\"2027-01-02\"", createText);
        await AddChargeAsync(studentId, 100, "2026-12-05");

        var payment = await PostPaymentAsync(_factory.SuperAdmin, studentId, 50, concession: 10);
        await AssertStatusAsync(payment, HttpStatusCode.Created);
        Assert.Contains("\"paymentDate\":\"2027-01-09\"", await payment.Content.ReadAsStringAsync());

        var ledgerText = await (await _factory.SuperAdmin.GetAsync($"/api/students/{studentId}/ledger")).Content.ReadAsStringAsync();
        Assert.Contains("\"dueDate\":\"2026-12-05\"", ledgerText);
        Assert.Contains("\"dueDate\":\"2027-01-05\"", ledgerText);
        Assert.Contains("\"date\":\"2027-01-02\"", ledgerText);
        Assert.Contains("\"date\":null", ledgerText);
        Assert.Contains("\"paymentDate\":\"2027-01-09\"", ledgerText);
        // Ledger charges are ordered by real due date.
        Assert.True(ledgerText.IndexOf("2026-12-05", StringComparison.Ordinal) < ledgerText.IndexOf("2027-01-05", StringComparison.Ordinal));

        var concessions = await (await _factory.SuperAdmin.GetAsync($"/api/dashboards/concessions?schoolId={schoolId}")).Content.ReadAsStringAsync();
        Assert.Contains("\"paymentDate\":\"2027-01-09\"", concessions);

        // No date in any response carries a time or offset.
        Assert.DoesNotMatch(new Regex("\"(dueDate|date|paymentDate)\":\"[^\"]*T"), ledgerText + createText + concessions);
    }

    [Theory]
    [InlineData("2026-02-30")]  // not a calendar date
    [InlineData("2026-13-01")]
    [InlineData("10/12/2026")]  // only yyyy-MM-dd is accepted
    [InlineData("2026-12-10T00:00:00")]
    [InlineData("next week")]
    [InlineData("")]
    public async Task Invalid_due_date_is_a_400(string dueDate)
    {
        var (_, studentId) = await IsolatedStudentAsync();
        var create = await _factory.SuperAdmin.PostAsJsonAsync($"/api/students/{studentId}/charges", new { chargeTypeId = "ct-books", chargeTypeName = "Books", amount = 100, dueDate });
        await AssertStatusAsync(create, HttpStatusCode.BadRequest);

        var chargeId = await AddChargeAsync(studentId, 100, "2026-12-05");
        var update = await _factory.SuperAdmin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 100, dueDate });
        await AssertStatusAsync(update, HttpStatusCode.BadRequest);

        var stored = await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.StudentId == studentId).Select(c => c.DueDate).ToListAsync());
        Assert.Equal(new[] { new DateOnly(2026, 12, 5) }, stored);
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("02/01/2027")]
    [InlineData("soon")]
    public async Task Invalid_charge_date_is_a_400(string date)
    {
        var (_, studentId) = await IsolatedStudentAsync();
        var create = await _factory.SuperAdmin.PostAsJsonAsync($"/api/students/{studentId}/charges", new { chargeTypeId = "ct-books", chargeTypeName = "Books", amount = 100, dueDate = "2027-01-05", date });
        await AssertStatusAsync(create, HttpStatusCode.BadRequest);
        Assert.Contains("date", await create.Content.ReadAsStringAsync());

        var chargeId = await AddChargeAsync(studentId, 100, "2027-01-05", "2027-01-01");
        var update = await _factory.SuperAdmin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 100, dueDate = "2027-01-05", date });
        await AssertStatusAsync(update, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Charge_date_is_kept_when_omitted_and_cleared_when_blank()
    {
        var (_, studentId) = await IsolatedStudentAsync();
        var chargeId = await AddChargeAsync(studentId, 100, "2027-01-05", "2027-01-01");

        await AssertStatusAsync(await _factory.SuperAdmin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 120, dueDate = "2027-01-06" }), HttpStatusCode.OK);
        Assert.Equal(new DateOnly(2027, 1, 1), await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.Id == chargeId).Select(c => c.Date).SingleAsync()));

        var cleared = await _factory.SuperAdmin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 120, dueDate = "2027-01-06", date = "" });
        await AssertStatusAsync(cleared, HttpStatusCode.OK);
        Assert.Contains("\"date\":null", await cleared.Content.ReadAsStringAsync());

        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries.Where(a => a.RecordId == chargeId && a.Field == "due_date").Select(a => new { a.OldValue, a.NewValue }).SingleAsync());
        Assert.Equal("2027-01-05", audit.OldValue);
        Assert.Equal("2027-01-06", audit.NewValue);
    }

    [Fact]
    public async Task Payment_is_allocated_oldest_due_first_across_a_year_boundary()
    {
        var (_, studentId) = await IsolatedStudentAsync();
        // Added newest first, so neither insertion order nor id order matches the due order.
        var feb = await AddChargeAsync(studentId, 400, "2027-02-05");
        var jan = await AddChargeAsync(studentId, 200, "2027-01-05");
        var dec = await AddChargeAsync(studentId, 100, "2026-12-05");
        var nov = await AddChargeAsync(studentId, 50, "2026-11-30");

        var payment = await CreatePaymentAsync(_factory.SuperAdmin, studentId, 300);

        var allocations = payment.GetProperty("allocations").EnumerateArray()
            .Select(a => (Charge: a.GetProperty("studentChargeId").GetString(), Amount: a.GetProperty("amountApplied").GetDecimal()))
            .ToList();
        Assert.Equal(new[] { (nov, 50m), (dec, 100m), (jan, 150m) }, allocations.ToArray());
        Assert.DoesNotContain(allocations, a => a.Charge == feb);
    }

    [Fact]
    public async Task Dashboard_groups_by_calendar_month_and_counts_only_charges_due_to_date()
    {
        var (schoolId, studentId) = await IsolatedStudentAsync();
        await AddChargeAsync(studentId, 400, "2027-02-05");
        await AddChargeAsync(studentId, 300, "2027-01-20");
        await AddChargeAsync(studentId, 200, "2027-01-05");
        await AddChargeAsync(studentId, 100, "2026-12-05");

        using var frozen = _factory.FreezeClock(Ist(2027, 1, 10));
        await CreatePaymentAsync(_factory.SuperAdmin, studentId, 150);

        var dashboard = await ReadJsonAsync(await _factory.SuperAdmin.GetAsync($"/api/dashboards/executive?schoolId={schoolId}"));
        var months = dashboard.GetProperty("collectionByMonth").EnumerateArray()
            .Select(m => (Month: m.GetProperty("month").GetString(), Collected: m.GetProperty("collected").GetDecimal(), Due: m.GetProperty("due").GetDecimal()))
            .ToArray();
        Assert.Equal(new[] { ("2026-12", 0m, 100m), ("2027-01", 150m, 500m), ("2027-02", 0m, 400m) }, months);

        // Due to 2027-01-10: December and 2027-01-05 (300); 150 paid against them, oldest first.
        Assert.Equal(300m, dashboard.GetProperty("totalDue").GetDecimal());
        Assert.Equal(150m, dashboard.GetProperty("totalBalance").GetDecimal());

        var defaulter = Assert.Single((await ReadJsonAsync(await _factory.SuperAdmin.GetAsync($"/api/dashboards/defaulters?schoolId={schoolId}"))).EnumerateArray());
        Assert.Equal(150m, defaulter.GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task Money_is_stored_with_exactly_two_decimals()
    {
        var (_, studentId) = await IsolatedStudentAsync();
        var chargeId = await AddChargeAsync(studentId, 100.005m, "2026-12-05");

        var stored = await _factory.WithDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT \"Amount\"::text AS \"Value\" FROM \"StudentCharges\" WHERE \"Id\" = {chargeId}")
            .ToListAsync());
        Assert.Equal(new[] { "100.01" }, stored);

        var payment = await CreatePaymentAsync(_factory.SuperAdmin, studentId, 33.333m);
        var paymentId = payment.GetProperty("id").GetString()!;
        var paid = await _factory.WithDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT \"AmountReceived\"::text || '/' || \"ConcessionGiven\"::text AS \"Value\" FROM \"Payments\" WHERE \"Id\" = {paymentId}")
            .ToListAsync());
        Assert.Equal(new[] { "33.33/0.00" }, paid);
    }

    [Fact]
    public async Task Amount_too_large_for_the_money_column_is_a_400()
    {
        var classId = await CreateClassAsync(_factory);
        var response = await _factory.Admin.PostAsJsonAsync("/api/fee-structures", new { classId, className = "Test Class", monthlyTuitionFee = 10_000_000_000m });
        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        Assert.False(await _factory.WithDbAsync(db => db.FeeStructures.AnyAsync(f => f.ClassId == classId)));

        var largest = await _factory.Admin.PostAsJsonAsync("/api/fee-structures", new { classId, className = "Test Class", monthlyTuitionFee = 9_999_999_999.99m });
        await AssertStatusAsync(largest, HttpStatusCode.Created);
    }
}
