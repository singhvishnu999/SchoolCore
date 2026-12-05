using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class DashboardService
{
    private readonly SchoolFeeContext _db;

    public DashboardService(SchoolFeeContext db)
    {
        _db = db;
    }

    public async Task<ExecutiveDashboardDto> GetExecutiveAsync(string? schoolId)
    {
        var totalCollected = await _db.Payments.Where(p => p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId)).SumAsync(p => p.AmountReceived);
        var studentCount = await _db.Students.Where(s => s.Status == "Active" && (schoolId == null || s.SchoolId == schoolId)).CountAsync();

        var byMonth = new Dictionary<string, (decimal Collected, decimal Due)>();
        var activeCharges = await _db.StudentCharges.Where(c => c.Status == "Active" && (schoolId == null || c.SchoolId == schoolId)).ToListAsync();
        var activePayments = await _db.Payments.Where(p => p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId)).ToListAsync();

        // Outstanding must net off concessions as well as cash (both are allocated to charges), matching per-student balances.
        var appliedByCharge = await ActiveAllocationsByChargeAsync(schoolId);
        // Headline due/outstanding are year-to-date: only charges already due count (the year's charges are generated up front).
        var today = FeeBalance.Today();
        var (totalDue, totalBalance) = FeeBalance.DueToDate(activeCharges, appliedByCharge, today);

        foreach (var charge in activeCharges)
        {
            var month = ToMonthKey(charge.DueDate);
            if (month is null) continue;
            if (!byMonth.ContainsKey(month)) byMonth[month] = (0, 0);
            byMonth[month] = (byMonth[month].Collected, byMonth[month].Due + charge.Amount);
        }

        foreach (var payment in activePayments)
        {
            var month = ToMonthKey(payment.PaymentDate);
            if (month is null) continue;
            if (!byMonth.ContainsKey(month)) byMonth[month] = (0, 0);
            byMonth[month] = (byMonth[month].Collected + payment.AmountReceived, byMonth[month].Due);
        }

        var classNameByStudent = await _db.Students
            .Where(s => schoolId == null || s.SchoolId == schoolId)
            .ToDictionaryAsync(s => s.Id, s => s.ClassName);
        var classRows = new Dictionary<string, (decimal Collected, decimal Due)>();

        // Class "Due" uses the same due-to-date rule as the headline total.
        foreach (var charge in activeCharges.Where(c => FeeBalance.IsDueBy(c.DueDate, today)))
        {
            if (!classNameByStudent.TryGetValue(charge.StudentId, out var className)) continue;
            if (!classRows.ContainsKey(className)) classRows[className] = (0, 0);
            classRows[className] = (classRows[className].Collected, classRows[className].Due + charge.Amount);
        }

        foreach (var payment in activePayments)
        {
            if (!classRows.ContainsKey(payment.ClassName)) classRows[payment.ClassName] = (0, 0);
            classRows[payment.ClassName] = (classRows[payment.ClassName].Collected + payment.AmountReceived, classRows[payment.ClassName].Due);
        }

        var collectionByMonth = byMonth.OrderBy(x => x.Key).Select(x => new MonthlyCollectionDto(x.Key, x.Value.Collected, x.Value.Due));
        var collectionByClass = classRows.OrderBy(x => x.Key).Select(x => new ClassCollectionDto(x.Key, x.Value.Collected, x.Value.Due));

        return new ExecutiveDashboardDto(totalDue, totalCollected, totalBalance, studentCount, collectionByMonth, collectionByClass);
    }

    public async Task<List<DefaulterDto>> GetDefaultersAsync(string? schoolId)
    {
        var students = await _db.Students.Where(s => s.Status == "Active" && (schoolId == null || s.SchoolId == schoolId)).ToListAsync();
        var studentIds = students.Select(s => s.Id).ToList();

        // Aggregate in two queries instead of 2+ queries per student; same due-to-date rules as the per-student fee status.
        var chargesByStudent = (await _db.StudentCharges
            .AsNoTracking()
            .Where(c => c.Status == "Active" && studentIds.Contains(c.StudentId))
            .ToListAsync())
            .ToLookup(c => c.StudentId);
        var appliedByCharge = await ActiveAllocationsByChargeAsync(schoolId);
        var today = FeeBalance.Today();

        var defaulters = new List<DefaulterDto>();

        foreach (var student in students)
        {
            var (_, balance) = FeeBalance.DueToDate(chargesByStudent[student.Id], appliedByCharge, today);
            if (balance <= 0) continue;
            defaulters.Add(new DefaulterDto(student.Id, student.AdmissionNo, student.Name, student.ClassName, student.ContactNo, balance));
        }

        return defaulters.OrderByDescending(d => d.Balance).ToList();
    }

    public async Task<List<ConcessionDto>> GetConcessionsAsync(string? schoolId)
    {
        var payments = await _db.Payments.Where(p => p.ConcessionGiven > 0 && p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId)).ToListAsync();
        return payments.Select(p => new ConcessionDto(p.Id, p.StudentName, p.AdmissionNo, p.ClassName, p.PaymentDate, p.ConcessionGiven, p.ReceivedBy)).ToList();
    }

    // Active (non-voided) payment allocations per charge id; concessions are allocated too, so they settle charges like cash.
    private Task<Dictionary<string, decimal>> ActiveAllocationsByChargeAsync(string? schoolId)
        => _db.Payments
            .Where(p => p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId))
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .Select(g => new { ChargeId = g.Key, Total = g.Sum(a => a.AmountApplied) })
            .ToDictionaryAsync(x => x.ChargeId, x => x.Total);

    // Slicing [..7] threw on short/non-ISO dates (manually entered due dates), failing the whole dashboard.
    private static string? ToMonthKey(string? date)
    {
        if (string.IsNullOrWhiteSpace(date)) return null;
        if (date.Length >= 7 && date[4] == '-') return date[..7];
        return DateTime.TryParse(date, out var parsed) ? parsed.ToString("yyyy-MM") : null;
    }
}
