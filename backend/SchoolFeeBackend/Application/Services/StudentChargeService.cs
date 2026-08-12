using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class StudentChargeService
{
    private readonly SchoolFeeContext _db;

    public StudentChargeService(SchoolFeeContext db)
    {
        _db = db;
    }

    public async Task<FeeStatusDto?> GetFeeStatusAsync(string studentId, string? requesterSchoolId)
    {
        var student = await _db.Students.FindAsync(studentId);
        if (student is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && student.SchoolId != requesterSchoolId))
        {
            return null;
        }

        var charges = await _db.StudentCharges.Where(c => c.StudentId == studentId && c.Status == "Active").ToListAsync();
        var totalDue = charges.Sum(c => c.Amount);
        var totalPaid = await _db.Payments
            .Where(p => p.StudentId == studentId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .SumAsync(a => a.AmountApplied);

        var academicYear = charges.FirstOrDefault()?.AcademicYear;
        if (string.IsNullOrWhiteSpace(academicYear))
        {
            var school = await _db.Schools.FindAsync(student.SchoolId);
            academicYear = school?.CurrentAcademicYear;
        }

        return new FeeStatusDto(studentId, academicYear ?? string.Empty, totalDue, totalPaid, totalDue - totalPaid);
    }

    public async Task<StudentLedgerDto?> GetStudentLedgerAsync(string studentId, string? requesterSchoolId)
    {
        var student = await _db.Students.FindAsync(studentId);
        if (student is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && student.SchoolId != requesterSchoolId))
        {
            return null;
        }

        var charges = await _db.StudentCharges
            .Where(c => c.StudentId == studentId)
            .OrderBy(c => c.DueDate)
            .Select(c => new StudentChargeDto(c.Id, c.SchoolId, c.StudentId, c.ChargeTypeId, c.ChargeTypeName, c.Date, c.Description, c.Remarks, c.Amount, c.DueDate, c.AcademicYear, c.Status))
            .ToListAsync();

        var payments = await _db.Payments
            .Where(p => p.StudentId == studentId)
            .OrderByDescending(p => p.PaymentDate)
            .Select(p => new PaymentDto(
                p.Id,
                p.SchoolId,
                p.StudentId,
                p.StudentName,
                p.AdmissionNo,
                p.ClassName,
                p.ReceiptNo,
                p.PaymentDate,
                p.AmountReceived,
                p.ConcessionGiven,
                p.Mode,
                p.ReceivedBy,
                p.Remarks,
                p.Status,
                p.Allocations.Select(a => new PaymentAllocationDto(a.Id, a.StudentChargeId, a.ChargeTypeName, a.AmountApplied))))
            .ToListAsync();

        return new StudentLedgerDto(charges, payments);
    }

    public async Task<StudentCharge?> AddStudentChargeAsync(string studentId, StudentChargeCreateRequest request, string? requesterSchoolId)
    {
        var student = await _db.Students.FindAsync(studentId);
        if (student is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && student.SchoolId != requesterSchoolId))
        {
            return null;
        }

        var existingChargeType = await _db.ChargeTypes.FindAsync(request.ChargeTypeId);
        var charge = new StudentCharge
        {
            SchoolId = student.SchoolId,
            StudentId = student.Id,
            ChargeTypeId = request.ChargeTypeId,
            ChargeTypeName = existingChargeType?.Name ?? request.ChargeTypeName,
            Date = request.Date,
            Description = request.Description ?? request.Remarks,
            Remarks = request.Remarks,
            Amount = request.Amount,
            DueDate = request.DueDate,
            AcademicYear = request.AcademicYear ?? string.Empty,
            Status = "Active",
        };

        _db.StudentCharges.Add(charge);
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = student.SchoolId,
            TableName = "student_charges",
            RecordId = charge.Id,
            Field = "amount",
            NewValue = charge.Amount.ToString(),
            ChangedBy = "system",
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = "Manual student charge added",
        });

        await _db.SaveChangesAsync();
        return charge;
    }

    public async Task<StudentChargeDto?> UpdateStudentChargeAsync(string studentId, string chargeId, StudentChargeUpdateRequest request, string? requesterSchoolId)
    {
        var charge = await _db.StudentCharges.FindAsync(chargeId);
        if (charge is null || charge.StudentId != studentId || (!string.IsNullOrWhiteSpace(requesterSchoolId) && charge.SchoolId != requesterSchoolId))
        {
            return null;
        }

        charge.Date = request.Date ?? charge.Date;
        charge.Description = request.Description ?? charge.Description;
        charge.Remarks = request.Remarks ?? charge.Remarks;
        charge.Amount = request.Amount;
        charge.DueDate = request.DueDate;

        await _db.SaveChangesAsync();

        return new StudentChargeDto(charge.Id, charge.SchoolId, charge.StudentId, charge.ChargeTypeId, charge.ChargeTypeName, charge.Date, charge.Description, charge.Remarks, charge.Amount, charge.DueDate, charge.AcademicYear, charge.Status);
    }

    public async Task<bool> DeleteStudentChargeAsync(string studentId, string chargeId, string? requesterSchoolId)
    {
        var charge = await _db.StudentCharges.FindAsync(chargeId);
        if (charge is null || charge.StudentId != studentId || (!string.IsNullOrWhiteSpace(requesterSchoolId) && charge.SchoolId != requesterSchoolId))
        {
            return false;
        }

        _db.StudentCharges.Remove(charge);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<BulkMonthlyTuitionResponse> GenerateBulkMonthlyTuitionAsync(BulkMonthlyTuitionRequest request, string? requesterSchoolId)
    {
        var startMonth = 4;
        if (!string.IsNullOrWhiteSpace(requesterSchoolId))
        {
            var school = await _db.Schools.FirstOrDefaultAsync(s => s.Id == requesterSchoolId);
            startMonth = school?.AcademicYearStartMonth ?? 4;
        }

        var academicStart = GetAcademicYearStartDateFromText(request.AcademicYear, startMonth);
        var dueDate = GetDueDate(academicStart, request.MonthIndex);
        var dueDateText = dueDate.ToString("yyyy-MM-dd");

        var studentQuery = _db.Students.Where(s => s.Status == "Active");
        if (!string.IsNullOrWhiteSpace(requesterSchoolId))
        {
            studentQuery = studentQuery.Where(s => s.SchoolId == requesterSchoolId);
        }

        if (!string.IsNullOrWhiteSpace(request.ClassId))
        {
            studentQuery = studentQuery.Where(s => s.ClassId == request.ClassId);
        }

        var students = await studentQuery.ToListAsync();
        var feeStructures = await _db.FeeStructures
            .Where(f => string.IsNullOrWhiteSpace(requesterSchoolId) || f.SchoolId == requesterSchoolId)
            .ToListAsync();
        var feeBySchoolAndClass = feeStructures
            .GroupBy(f => $"{f.SchoolId}|{f.ClassId}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var existingTuitionCharges = (await _db.StudentCharges
            .Where(c => c.ChargeTypeId == "ct-tuition" && c.AcademicYear == request.AcademicYear && c.DueDate == dueDateText && c.Status == "Active" && (string.IsNullOrWhiteSpace(requesterSchoolId) || c.SchoolId == requesterSchoolId))
            .Select(c => c.StudentId)
            .ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var charges = new List<StudentCharge>();
        var skippedMissingFeeStructure = 0;
        var skippedAlreadyExists = 0;

        foreach (var student in students)
        {
            if (existingTuitionCharges.Contains(student.Id))
            {
                skippedAlreadyExists++;
                continue;
            }

            var feeKey = $"{student.SchoolId}|{student.ClassId}";
            if (!feeBySchoolAndClass.TryGetValue(feeKey, out var feeStructure))
            {
                skippedMissingFeeStructure++;
                continue;
            }

            charges.Add(new StudentCharge
            {
                SchoolId = student.SchoolId,
                StudentId = student.Id,
                ChargeTypeId = "ct-tuition",
                ChargeTypeName = "Tuition",
                Description = $"Tuition — {dueDate:yyyy-MM}",
                Amount = feeStructure.MonthlyTuitionFee,
                DueDate = dueDateText,
                AcademicYear = request.AcademicYear,
                Status = "Active",
            });
        }

        if (charges.Any())
        {
            _db.StudentCharges.AddRange(charges);
            await _db.SaveChangesAsync();
        }

        return new BulkMonthlyTuitionResponse(charges.Count, skippedMissingFeeStructure, skippedAlreadyExists);
    }

    private static DateTime GetAcademicYearStartDateFromText(string academicYear, int startMonth)
    {
        if (string.IsNullOrWhiteSpace(academicYear))
        {
            return GetAcademicYearStartDate(DateTime.UtcNow, startMonth);
        }

        var parts = academicYear.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 1 && int.TryParse(parts[0], out var year))
        {
            return new DateTime(year, startMonth, 1);
        }

        return GetAcademicYearStartDate(DateTime.UtcNow, startMonth);
    }

    private static DateTime GetAcademicYearStartDate(DateTime now, int startMonth)
    {
        var year = now.Month < startMonth ? now.Year - 1 : now.Year;
        return new DateTime(year, startMonth, 1);
    }

    private static DateTime GetDueDate(DateTime academicStart, int monthIndex, int day = 5)
    {
        var month = academicStart.AddMonths(monthIndex - 1);
        var dayInMonth = Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month));
        return new DateTime(month.Year, month.Month, dayInMonth);
    }
}
