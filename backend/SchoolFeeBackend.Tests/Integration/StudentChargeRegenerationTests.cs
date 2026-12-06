using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Changing a student's class or transport replaces only the current year's future (due after today, IST) charges
/// that have no active payment; past-due and paid charges are never touched.
/// The clock is frozen at 10 September of the academic year: April-September charges are past due, October-March future.
/// </summary>
[Collection(ApiCollection.Name)]
public class StudentChargeRegenerationTests
{
    private readonly ApiFactory _factory;

    public StudentChargeRegenerationTests(ApiFactory factory) => _factory = factory;

    private Task<List<StudentCharge>> ChargesAsync(string studentId, string chargeTypeId)
        => _factory.WithDbAsync(db => db.StudentCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.ChargeTypeId == chargeTypeId && c.Status == "Active")
            .OrderBy(c => c.DueDate)
            .ToListAsync());

    [Fact]
    public async Task Class_change_replaces_only_future_unpaid_tuition()
    {
        var year = await AcademicStartYearAsync(_factory);
        var newClassId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, newClassId, 750);

        using var frozen = _factory.FreezeClock(Ist(year, 9, 10));
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin, "cls-nur");
        var tuitionBefore = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(12, tuitionBefore.Count);
        Assert.All(tuitionBefore, c => Assert.Equal(500m, c.Amount));
        var otherChargesBefore = await _factory.WithDbAsync(db => db.StudentCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.ChargeTypeId != "ct-tuition").Select(c => new { c.Id, c.Amount, c.DueDate }).OrderBy(c => c.Id).ToListAsync());

        // Pay everything due up to and including October: October's tuition is future but paid in advance.
        var october = $"{year}-10-05";
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var throughOctober = ledger.ActiveCharges.Where(c => string.CompareOrdinal(c.DueDate, october) <= 0).Sum(c => c.Amount);
        await CreatePaymentAsync(_factory.Admin, studentId, throughOctober);

        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, newClassId));
        await AssertStatusAsync(update, HttpStatusCode.OK);

        var tuitionAfter = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(12, tuitionAfter.Count);
        Assert.Equal(12, tuitionAfter.Select(c => c.DueDate[..7]).Distinct().Count());

        var pastDue = tuitionAfter.Where(c => string.CompareOrdinal(c.DueDate, $"{year}-09-10") <= 0).ToList();
        Assert.Equal(6, pastDue.Count); // April-September
        Assert.All(pastDue, c => Assert.Equal(500m, c.Amount));
        Assert.Equal(tuitionBefore.Take(6).Select(c => c.Id), pastDue.Select(c => c.Id));

        var paidFuture = Assert.Single(tuitionAfter, c => c.DueDate == october);
        Assert.Equal(500m, paidFuture.Amount);
        Assert.Equal(tuitionBefore.Single(c => c.DueDate == october).Id, paidFuture.Id);

        var replaced = tuitionAfter.Where(c => string.CompareOrdinal(c.DueDate, october) > 0).ToList();
        Assert.Equal(5, replaced.Count); // November-March
        Assert.All(replaced, c => Assert.Equal(750m, c.Amount));
        Assert.DoesNotContain(replaced, c => tuitionBefore.Any(b => b.Id == c.Id));

        // Non-tuition charges (exam fees, rules, ...) are untouched, and the old unpaid charges are gone (not voided).
        var otherChargesAfter = await _factory.WithDbAsync(db => db.StudentCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.ChargeTypeId != "ct-tuition").Select(c => new { c.Id, c.Amount, c.DueDate }).OrderBy(c => c.Id).ToListAsync());
        Assert.Equal(otherChargesBefore, otherChargesAfter);
        Assert.Equal(12, await _factory.WithDbAsync(db => db.StudentCharges.CountAsync(c => c.StudentId == studentId && c.ChargeTypeId == "ct-tuition")));

        // The payment's allocations still point at existing charges.
        var ledgerAfter = await GetLedgerAsync(_factory.Admin, studentId);
        var chargeIds = ledgerAfter.Charges.Select(c => c.Id).ToHashSet();
        Assert.All(ledgerAfter.Payments.SelectMany(p => p.Allocations), a => Assert.Contains(a.ChargeId, chargeIds));

        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries.SingleAsync(a => a.RecordId == studentId && a.Field == "charges"));
        Assert.Equal(ApiFactory.AdminUser, audit.ChangedBy);
        Assert.Contains("5 x 500.00", audit.OldValue);
        Assert.Contains("5 x 750.00", audit.NewValue);
    }

    [Fact]
    public async Task Charge_due_today_is_not_replaced()
    {
        var year = await AcademicStartYearAsync(_factory);
        var newClassId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, newClassId, 640);

        // 00:30 IST on 5 October: the October charge is due today (even though it is still 4 October in UTC).
        using var frozen = _factory.FreezeClock(Ist(year, 10, 5, 0, 30));
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin, "cls-nur");

        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, newClassId)), HttpStatusCode.OK);

        var tuition = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(500m, tuition.Single(c => c.DueDate == $"{year}-10-05").Amount);
        Assert.Equal(5, tuition.Count(c => c.Amount == 640m));
    }

    [Fact]
    public async Task Moving_to_a_class_without_fee_structure_removes_future_unpaid_tuition()
    {
        var year = await AcademicStartYearAsync(_factory);
        var noFeeClassId = await CreateClassAsync(_factory);

        using var frozen = _factory.FreezeClock(Ist(year, 9, 10));
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin, "cls-nur");

        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, noFeeClassId)), HttpStatusCode.OK);

        var tuition = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(6, tuition.Count);
        Assert.All(tuition, c => Assert.True(string.CompareOrdinal(c.DueDate, $"{year}-09-10") <= 0));
    }

    [Fact]
    public async Task Transport_opt_in_area_change_and_opt_out_regenerate_future_transport_only()
    {
        var year = await AcademicStartYearAsync(_factory);
        using var frozen = _factory.FreezeClock(Ist(year, 9, 10));
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin, "cls-nur");
        Assert.Empty(await ChargesAsync(studentId, "ct-transport"));
        var tuitionIds = (await ChargesAsync(studentId, "ct-tuition")).Select(c => c.Id).ToList();

        // Opt in: transport for October-March only (past months are not back-charged).
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}",
            TestStudentBody(admissionNo, "cls-nur", transportOpted: true, transportArea: "Dehri")), HttpStatusCode.OK);
        var dehri = await ChargesAsync(studentId, "ct-transport");
        Assert.Equal(6, dehri.Count);
        Assert.All(dehri, c => Assert.Equal(350m, c.Amount));
        Assert.Equal($"{year}-10-05", dehri.First().DueDate);

        // Pay up to October, then change area: October (paid) keeps the old fee, November-March use the new one.
        var october = $"{year}-10-05";
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        await CreatePaymentAsync(_factory.Admin, studentId, ledger.TotalOutstandingThrough(october));

        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}",
            TestStudentBody(admissionNo, "cls-nur", transportOpted: true, transportArea: "Moresarai")), HttpStatusCode.OK);
        var moresarai = await ChargesAsync(studentId, "ct-transport");
        Assert.Equal(6, moresarai.Count);
        Assert.Equal(350m, moresarai.Single(c => c.DueDate == october).Amount);
        Assert.All(moresarai.Where(c => c.DueDate != october), c => Assert.Equal(300m, c.Amount));

        // Opt out: unpaid future transport is removed; the paid October charge stays.
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}",
            TestStudentBody(admissionNo, "cls-nur", transportOpted: false, transportArea: "Moresarai")), HttpStatusCode.OK);
        var optedOut = await ChargesAsync(studentId, "ct-transport");
        Assert.Equal(october, Assert.Single(optedOut).DueDate);

        // Tuition was never touched by transport changes.
        Assert.Equal(tuitionIds, (await ChargesAsync(studentId, "ct-tuition")).Select(c => c.Id).ToList());
    }

    [Fact]
    public async Task Future_charge_allocated_only_to_a_voided_payment_is_voided_not_deleted()
    {
        var year = await AcademicStartYearAsync(_factory);
        var newClassId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, newClassId, 820);

        using var frozen = _factory.FreezeClock(Ist(year, 9, 10));
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin, "cls-nur");
        var october = $"{year}-10-05";
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var paymentId = (await CreatePaymentAsync(_factory.Admin, studentId, ledger.TotalOutstandingThrough(october))).GetProperty("id").GetString();
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Voided for the test", changedBy = "x" }), HttpStatusCode.NoContent);
        var octoberChargeId = (await ChargesAsync(studentId, "ct-tuition")).Single(c => c.DueDate == october).Id;

        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, newClassId)), HttpStatusCode.OK);

        var octoberCharge = await _factory.WithDbAsync(db => db.StudentCharges.AsNoTracking().SingleAsync(c => c.Id == octoberChargeId));
        Assert.Equal("Voided", octoberCharge.Status);
        var tuition = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(820m, tuition.Single(c => c.DueDate == october).Amount);
        Assert.Equal(6, tuition.Count(c => c.Amount == 820m));
    }
}

internal static class LedgerExtensions
{
    /// <summary>Unpaid amount of active charges due on or before the given date.</summary>
    public static decimal TotalOutstandingThrough(this Ledger ledger, string date)
    {
        var applied = ledger.AppliedByCharge();
        return ledger.ActiveCharges
            .Where(c => string.CompareOrdinal(c.DueDate, date) <= 0)
            .Sum(c => Math.Max(0, c.Amount - applied.GetValueOrDefault(c.Id)));
    }
}
