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
        var totalDue = await _db.StudentCharges.Where(c => c.Status == "Active" && (schoolId == null || c.SchoolId == schoolId)).SumAsync(c => c.Amount);
        var totalCollected = await _db.Payments.Where(p => p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId)).SumAsync(p => p.AmountReceived);
        var studentCount = await _db.Students.Where(s => s.Status == "Active" && (schoolId == null || s.SchoolId == schoolId)).CountAsync();

        var byMonth = new Dictionary<string, (decimal Collected, decimal Due)>();
        var activeCharges = await _db.StudentCharges.Where(c => c.Status == "Active" && (schoolId == null || c.SchoolId == schoolId)).ToListAsync();
        var activePayments = await _db.Payments.Where(p => p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId)).ToListAsync();

        foreach (var charge in activeCharges)
        {
            var month = charge.DueDate[..7];
            if (!byMonth.ContainsKey(month)) byMonth[month] = (0, 0);
            byMonth[month] = (byMonth[month].Collected, byMonth[month].Due + charge.Amount);
        }

        foreach (var payment in activePayments)
        {
            var month = payment.PaymentDate[..7];
            if (!byMonth.ContainsKey(month)) byMonth[month] = (0, 0);
            byMonth[month] = (byMonth[month].Collected + payment.AmountReceived, byMonth[month].Due);
        }

        var students = await _db.Students.ToListAsync();
        var classRows = new Dictionary<string, (decimal Collected, decimal Due)>();

        foreach (var charge in activeCharges)
        {
            var student = students.FirstOrDefault(s => s.Id == charge.StudentId);
            if (student is null) continue;
            var className = student.ClassName;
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

        return new ExecutiveDashboardDto(totalDue, totalCollected, totalDue - totalCollected, studentCount, collectionByMonth, collectionByClass);
    }

    public async Task<List<DefaulterDto>> GetDefaultersAsync(string? schoolId)
    {
        var students = await _db.Students.Where(s => s.Status == "Active" && (schoolId == null || s.SchoolId == schoolId)).ToListAsync();
        var defaulters = new List<DefaulterDto>();

        foreach (var student in students)
        {
            var status = await ComputeFeeStatusAsync(student.Id);
            if (status.Balance <= 0) continue;
            defaulters.Add(new DefaulterDto(student.Id, student.AdmissionNo, student.Name, student.ClassName, student.ContactNo, status.Balance));
        }

        return defaulters.OrderByDescending(d => d.Balance).ToList();
    }

    public async Task<List<ConcessionDto>> GetConcessionsAsync(string? schoolId)
    {
        var payments = await _db.Payments.Where(p => p.ConcessionGiven > 0 && p.Status == "Active" && (schoolId == null || p.SchoolId == schoolId)).ToListAsync();
        return payments.Select(p => new ConcessionDto(p.Id, p.StudentName, p.AdmissionNo, p.ClassName, p.PaymentDate, p.ConcessionGiven, p.ReceivedBy)).ToList();
    }

    private async Task<FeeStatusDto> ComputeFeeStatusAsync(string studentId)
    {
        var charges = await _db.StudentCharges.Where(c => c.StudentId == studentId && c.Status == "Active").ToListAsync();
        var totalDue = charges.Sum(c => c.Amount);
        var totalPaid = await _db.Payments
            .Where(p => p.StudentId == studentId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .SumAsync(a => a.AmountApplied);

        var academicYear = charges.FirstOrDefault()?.AcademicYear;
        if (string.IsNullOrWhiteSpace(academicYear))
        {
            var student = await _db.Students.FindAsync(studentId);
            if (student is not null)
            {
                var school = await _db.Schools.FindAsync(student.SchoolId);
                academicYear = school?.CurrentAcademicYear;
            }
        }

        return new FeeStatusDto(studentId, academicYear ?? string.Empty, totalDue, totalPaid, totalDue - totalPaid);
    }
}
