using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class PaymentService
{
    private readonly SchoolFeeContext _db;

    public PaymentService(SchoolFeeContext db)
    {
        _db = db;
    }

    public async Task<Payment?> CreatePaymentAsync(PaymentCreateRequest request, string? requesterSchoolId)
    {
        var student = await _db.Students.FindAsync(request.StudentId);
        if (student is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && student.SchoolId != requesterSchoolId))
        {
            return null;
        }

        var outstandingCharges = await _db.StudentCharges
            .Where(c => c.StudentId == request.StudentId && c.Status == "Active")
            .OrderBy(c => c.DueDate)
            .ToListAsync();

        var paidSoFar = await _db.Payments
            .Where(p => p.StudentId == request.StudentId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .ToDictionaryAsync(g => g.Key, g => g.Sum(a => a.AmountApplied));

        var remaining = request.AmountReceived + request.ConcessionGiven;
        var allocations = new List<PaymentAllocation>();

        foreach (var charge in outstandingCharges)
        {
            if (remaining <= 0) break;

            var alreadyPaid = paidSoFar.GetValueOrDefault(charge.Id, 0);
            var chargeBalance = charge.Amount - alreadyPaid;
            if (chargeBalance <= 0) continue;

            var applied = Math.Min(remaining, chargeBalance);
            allocations.Add(new PaymentAllocation
            {
                PaymentId = string.Empty,
                StudentChargeId = charge.Id,
                ChargeTypeName = charge.ChargeTypeName,
                AmountApplied = applied,
            });
            remaining -= applied;
        }

        var receiptNumber = await _db.Payments.CountAsync() + 1;
        var payment = new Payment
        {
            SchoolId = student.SchoolId,
            StudentId = student.Id,
            StudentName = student.Name,
            AdmissionNo = student.AdmissionNo,
            ClassName = student.ClassName,
            ReceiptNo = $"RPS-{receiptNumber:D5}",
            PaymentDate = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            AmountReceived = request.AmountReceived,
            ConcessionGiven = request.ConcessionGiven,
            Mode = request.Mode,
            ReceivedBy = request.ReceivedBy,
            Remarks = request.Remarks,
            Status = "Active",
            Allocations = allocations,
        };

        foreach (var allocation in payment.Allocations)
        {
            allocation.PaymentId = payment.Id;
        }

        _db.Payments.Add(payment);
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = payment.SchoolId,
            TableName = "payments",
            RecordId = payment.Id,
            Field = "amount_received",
            NewValue = payment.AmountReceived.ToString(),
            ChangedBy = payment.ReceivedBy,
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = "Fee collection entry",
        });

        await _db.SaveChangesAsync();
        return payment;
    }

    public async Task<Payment?> GetPaymentAsync(string id, string? requesterSchoolId)
    {
        var payment = await _db.Payments.Include(p => p.Allocations).FirstOrDefaultAsync(p => p.Id == id);
        if (payment is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && payment.SchoolId != requesterSchoolId))
        {
            return null;
        }

        return payment;
    }

    public async Task<bool> VoidPaymentAsync(string id, PaymentVoidRequest request, string? requesterSchoolId)
    {
        var payment = await _db.Payments.FindAsync(id);
        if (payment is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && payment.SchoolId != requesterSchoolId)) return false;

        payment.Status = "Voided";
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = payment.SchoolId,
            TableName = "payments",
            RecordId = payment.Id,
            Field = "status",
            OldValue = "Active",
            NewValue = "Voided",
            ChangedBy = request.ChangedBy,
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = request.Reason,
        });

        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<FeeStatusDto> ComputeFeeStatusAsync(string studentId)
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
