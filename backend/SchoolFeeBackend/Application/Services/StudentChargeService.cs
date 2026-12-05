using System.ComponentModel.DataAnnotations;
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
        var appliedByCharge = await _db.Payments
            .Where(p => p.StudentId == studentId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .Select(g => new { ChargeId = g.Key, Total = g.Sum(a => a.AmountApplied) })
            .ToDictionaryAsync(x => x.ChargeId, x => x.Total);

        // Due/paid/balance cover only charges due to date; upcoming months (and advance payments on them) are excluded.
        var (totalDue, balance) = FeeBalance.DueToDate(charges, appliedByCharge, FeeBalance.Today());
        var totalPaid = totalDue - balance;

        var academicYear = charges.FirstOrDefault()?.AcademicYear;
        if (string.IsNullOrWhiteSpace(academicYear))
        {
            var school = await _db.Schools.FindAsync(student.SchoolId);
            academicYear = school?.CurrentAcademicYear;
        }

        return new FeeStatusDto(studentId, academicYear ?? string.Empty, totalDue, totalPaid, balance);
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
        var academicYear = request.AcademicYear;
        if (string.IsNullOrWhiteSpace(academicYear))
        {
            var school = await _db.Schools.FindAsync(student.SchoolId);
            academicYear = school?.CurrentAcademicYear;
        }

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
            DueDate = NormalizeDate(request.DueDate),
            AcademicYear = academicYear ?? string.Empty,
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

        var allocatedAmount = await GetActiveAllocatedAmountAsync(charge.Id);
        if (request.Amount < allocatedAmount)
        {
            throw new ValidationException($"Amount cannot be lower than the {allocatedAmount} already paid against this charge.");
        }

        charge.Date = request.Date ?? charge.Date;
        charge.Description = request.Description ?? charge.Description;
        charge.Remarks = request.Remarks ?? charge.Remarks;
        charge.Amount = request.Amount;
        charge.DueDate = NormalizeDate(request.DueDate);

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

        // Removing a charge that active payments were allocated to would leave those allocations counted as paid
        // against nothing, understating the student's balance.
        if (await GetActiveAllocatedAmountAsync(charge.Id) > 0)
        {
            throw new ValidationException("This charge has payments allocated to it. Void those payments before deleting the charge.");
        }

        _db.StudentCharges.Remove(charge);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<BulkMonthlyTuitionResponse> GenerateBulkMonthlyTuitionAsync(BulkMonthlyTuitionRequest request, string? requesterSchoolId)
    {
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

        // Each student's due month depends on their own school's academic-year start month (not a fixed April
        // when no school is specified).
        var schoolIds = students.Select(s => s.SchoolId).Distinct().ToList();
        var startMonthBySchool = await _db.Schools
            .Where(s => schoolIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.AcademicYearStartMonth);

        // Idempotency: a student already holding an active tuition charge for the same calendar month is skipped,
        // regardless of how the academic year text was written ("2026-27" vs "2026-2027") or the exact due day.
        var studentIds = students.Select(s => s.Id).ToList();
        var existingTuitionMonths = (await _db.StudentCharges
            .Where(c => c.ChargeTypeId == "ct-tuition" && c.Status == "Active" && studentIds.Contains(c.StudentId))
            .Select(c => new { c.StudentId, c.DueDate })
            .ToListAsync())
            .Where(c => c.DueDate != null && c.DueDate.Length >= 7)
            .Select(c => $"{c.StudentId}|{c.DueDate[..7]}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var charges = new List<StudentCharge>();
        var skippedMissingFeeStructure = 0;
        var skippedAlreadyExists = 0;

        foreach (var student in students)
        {
            var startMonth = startMonthBySchool.TryGetValue(student.SchoolId, out var schoolStartMonth) && schoolStartMonth is >= 1 and <= 12 ? schoolStartMonth : 4;
            var academicStart = GetAcademicYearStartDateFromText(request.AcademicYear, startMonth);
            var dueDate = GetDueDate(academicStart, request.MonthIndex);
            var dueDateText = dueDate.ToString("yyyy-MM-dd");

            if (existingTuitionMonths.Contains($"{student.Id}|{dueDate:yyyy-MM}"))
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
        if (parts.Length >= 1 && int.TryParse(parts[0], out var year) && year is >= 1900 and <= 9000)
        {
            return new DateTime(year, startMonth, 1);
        }

        return GetAcademicYearStartDate(DateTime.UtcNow, startMonth);
    }

    private Task<decimal> GetActiveAllocatedAmountAsync(string chargeId)
        => _db.Payments
            .Where(p => p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .Where(a => a.StudentChargeId == chargeId)
            .SumAsync(a => a.AmountApplied);

    // Due dates are compared/sorted as text (allocation order, month grouping, idempotency), so store them as yyyy-MM-dd.
    private static string NormalizeDate(string value)
        => DateTime.TryParse(value, out var parsed) ? parsed.ToString("yyyy-MM-dd") : value;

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
