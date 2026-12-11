using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class PaymentService
{
    private readonly SchoolFeeContext _db;
    private readonly SchoolClock _clock;

    public PaymentService(SchoolFeeContext db, SchoolClock? clock = null)
    {
        _db = db;
        _clock = clock ?? SchoolClock.System;
    }

    // Arbitrary application-wide key for pg_advisory_xact_lock; serializes payment creation, voids and charge edits/deletes.
    internal const long PaymentCreationLockKey = 727_001;

    /// <summary>
    /// Takes the ledger lock for the current transaction (must be called inside one). Anything that reads allocations
    /// to decide what may change (payment allocation, void, charge amount edits and deletes) holds it, so it never acts
    /// on a stale view while another such change is in flight.
    /// </summary>
    internal static Task LockLedgerAsync(SchoolFeeContext db)
        => db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", PaymentCreationLockKey);

    /// <returns>The payment, or null when the student does not exist or is outside the caller's scope.</returns>
    public async Task<Payment?> CreatePaymentAsync(PaymentCreateRequest request, TenantScope scope)
    {
        // Amounts are kept to paise; validation applies to the rounded values that will be stored.
        request = request with
        {
            AmountReceived = Money.Round(request.AmountReceived),
            ConcessionGiven = Money.Round(request.ConcessionGiven),
        };

        // DataAnnotations on positional record parameters are not enforced by the endpoint filter, so validate here.
        if (request.AmountReceived <= 0)
        {
            throw new ValidationException("Amount received must be greater than zero.");
        }

        if (request.ConcessionGiven < 0)
        {
            throw new ValidationException("Concession cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(request.StudentId))
        {
            return null;
        }

        var student = await _db.Students.FindAsync(request.StudentId);
        if (student is null || !scope.CanAccess(student.SchoolId))
        {
            return null;
        }

        // Concurrent payments must not both allocate the same outstanding balance (receipt numbers come from the
        // school's counter row, which is also row-locked by the increment below).
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockLedgerAsync(_db);

        var outstandingCharges = await _db.StudentCharges
            .Where(c => c.StudentId == request.StudentId && c.Status == "Active")
            .OrderBy(c => c.DueDate) // oldest due first (a real date, so 2027-01-05 comes after 2026-12-05)
            .ToListAsync();

        var paidSoFar = await _db.Payments
            .Where(p => p.StudentId == request.StudentId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .ToDictionaryAsync(g => g.Key, g => g.Sum(a => a.AmountApplied));

        var totalOutstanding = Money.Round(outstandingCharges.Sum(c => Math.Max(0, c.Amount - paidSoFar.GetValueOrDefault(c.Id, 0))));
        var remaining = request.AmountReceived + request.ConcessionGiven;
        if (remaining > totalOutstanding)
        {
            // Any excess would be recorded as received but never allocated, so it would vanish from the student's balance.
            throw new ValidationException($"Amount received plus concession ({remaining}) exceeds the outstanding balance ({totalOutstanding}).");
        }

        var allocations = new List<PaymentAllocation>();

        foreach (var charge in outstandingCharges)
        {
            if (remaining <= 0) break;

            var alreadyPaid = paidSoFar.GetValueOrDefault(charge.Id, 0);
            var chargeBalance = Money.Round(charge.Amount - alreadyPaid);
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

        var receiptNumber = await NextReceiptNumberAsync(_db, student.SchoolId);
        var receiptPrefix = await _db.Schools.Where(s => s.Id == student.SchoolId).Select(s => s.ReceiptPrefix).SingleAsync();
        var payment = new Payment
        {
            SchoolId = student.SchoolId,
            StudentId = student.Id,
            StudentName = student.Name,
            AdmissionNo = student.AdmissionNo,
            ClassName = student.ClassName,
            ReceiptNo = FormatReceiptNo(receiptPrefix, receiptNumber),
            // Business date in IST (a receipt issued at 00:30 IST belongs to that day, not the previous UTC day).
            PaymentDate = _clock.Today,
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
        await transaction.CommitAsync();
        return payment;
    }

    /// <summary>"{prefix}-{number:D5}", e.g. RPS-00042.</summary>
    public static string FormatReceiptNo(string prefix, int number)
        => $"{prefix}-{number.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Atomically takes the school's next receipt number (creating its counter at 1 if missing). Must run inside the
    /// payment transaction: the counter row stays locked until commit, and a rollback gives the number back, so each
    /// school's sequence has neither duplicates nor gaps.
    /// </summary>
    internal static async Task<int> NextReceiptNumberAsync(SchoolFeeContext db, string schoolId)
    {
        var numbers = await db.Database.SqlQuery<int>($@"
            INSERT INTO ""ReceiptCounters"" (""SchoolId"", ""LastNumber"") VALUES ({schoolId}, 1)
            ON CONFLICT (""SchoolId"") DO UPDATE SET ""LastNumber"" = ""ReceiptCounters"".""LastNumber"" + 1
            RETURNING ""LastNumber"" AS ""Value""").ToListAsync();
        return numbers.Single();
    }

    /// <summary>API shape of a payment (same JSON fields the entity used to serialize, minus allocation.paymentId).</summary>
    public static PaymentDto ToDto(Payment payment) => new(
        payment.Id,
        payment.SchoolId,
        payment.StudentId,
        payment.StudentName,
        payment.AdmissionNo,
        payment.ClassName,
        payment.ReceiptNo,
        payment.PaymentDate,
        payment.AmountReceived,
        payment.ConcessionGiven,
        payment.Mode,
        payment.ReceivedBy,
        payment.Remarks,
        payment.Status,
        payment.Allocations.Select(a => new PaymentAllocationDto(a.Id, a.StudentChargeId, a.ChargeTypeName, a.AmountApplied)).ToList());

    public async Task<Payment?> GetPaymentAsync(string id, TenantScope scope)
    {
        var payment = await _db.Payments.Include(p => p.Allocations).FirstOrDefaultAsync(p => p.Id == id);
        if (payment is null || !scope.CanAccess(payment.SchoolId))
        {
            return null;
        }

        return payment;
    }

    /// <returns>The printable receipt, or null when the payment does not exist or is outside the caller's scope.</returns>
    public async Task<ReceiptDto?> GetReceiptAsync(string id, TenantScope scope)
    {
        var payment = await GetPaymentAsync(id, scope);
        if (payment is null)
        {
            return null;
        }

        // Always the payment's own school (never the caller's), so a SuperAdmin prints the right letterhead.
        var school = await _db.Schools.AsNoTracking()
            .Where(s => s.Id == payment.SchoolId)
            .Select(s => new ReceiptSchoolDto(s.Id, s.Name, s.Address, s.Location, s.PrincipalPhone ?? s.DirectorPhone, s.Email))
            .SingleOrDefaultAsync() ?? new ReceiptSchoolDto(payment.SchoolId, string.Empty, null, null, null, null);

        var student = await _db.Students.AsNoTracking()
            .Where(s => s.Id == payment.StudentId && s.SchoolId == payment.SchoolId)
            .Select(s => new { s.FatherName })
            .SingleOrDefaultAsync();

        var chargeIds = payment.Allocations.Select(a => a.StudentChargeId).Distinct().ToList();
        var charges = await _db.StudentCharges.AsNoTracking()
            .Where(c => chargeIds.Contains(c.Id) && c.SchoolId == payment.SchoolId)
            .ToDictionaryAsync(c => c.Id, c => new { c.Description, c.DueDate });

        var items = payment.Allocations
            .Select(a =>
            {
                var charge = charges.GetValueOrDefault(a.StudentChargeId);
                return new ReceiptItemDto(a.StudentChargeId, a.ChargeTypeName, charge?.Description, charge?.DueDate, a.AmountApplied);
            })
            .OrderBy(i => i.DueDate ?? DateOnly.MaxValue)
            .ThenBy(i => i.ChargeTypeName, StringComparer.Ordinal)
            .ToList();

        decimal? balanceDue = student is null ? null : (await ComputeFeeStatusAsync(payment.StudentId)).Balance;

        return new ReceiptDto(ToDto(payment), school, student?.FatherName, items, balanceDue, _clock.Today);
    }

    public async Task<bool> VoidPaymentAsync(string id, PaymentVoidRequest request, TenantScope scope)
    {
        var payment = await _db.Payments.FindAsync(id);
        if (payment is null || !scope.CanAccess(payment.SchoolId)) return false;
        if (payment.Status == "Voided") return true;

        // Concurrent voids of one payment must not both see it Active (each would write a "Voided" audit entry).
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockLedgerAsync(_db);
        await _db.Entry(payment).ReloadAsync();
        if (payment.Status == "Voided") return true;

        var previousStatus = payment.Status;
        payment.Status = "Voided";
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = payment.SchoolId,
            TableName = "payments",
            RecordId = payment.Id,
            Field = "status",
            OldValue = previousStatus,
            NewValue = "Voided",
            ChangedBy = request.ChangedBy,
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = request.Reason,
        });

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<FeeStatusDto> ComputeFeeStatusAsync(string studentId)
    {
        var charges = await _db.StudentCharges.Where(c => c.StudentId == studentId && c.Status == "Active").ToListAsync();
        var appliedByCharge = await _db.Payments
            .Where(p => p.StudentId == studentId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .Select(g => new { ChargeId = g.Key, Total = g.Sum(a => a.AmountApplied) })
            .ToDictionaryAsync(x => x.ChargeId, x => x.Total);

        // Same due-to-date rules as StudentChargeService.GetFeeStatusAsync.
        var (totalDue, balance) = FeeBalance.DueToDate(charges, appliedByCharge, _clock.Today);
        var totalPaid = totalDue - balance;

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

        return new FeeStatusDto(studentId, academicYear ?? string.Empty, totalDue, totalPaid, balance);
    }
}
