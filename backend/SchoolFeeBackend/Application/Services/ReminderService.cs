using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Records that a fee reminder was sent to a student's parents. The reminder itself goes out from the user's own phone
/// (a WhatsApp link) or on paper (a printed letter); the app only keeps the fact, as an audit entry of the student
/// (table "students", field "reminder"), so it shows on the student's History tab and in the audit log. No schema change.
/// </summary>
public class ReminderService
{
    public const string Field = "reminder";

    private readonly SchoolFeeContext _db;
    private readonly AuditLogService _auditLog;
    private readonly SchoolClock _clock;

    public ReminderService(SchoolFeeContext db, AuditLogService auditLog, SchoolClock? clock = null)
    {
        _db = db;
        _auditLog = auditLog;
        _clock = clock ?? SchoolClock.System;
    }

    /// <summary>Null when the student does not exist or belongs to another school (the endpoint answers 404).</summary>
    public async Task<ReminderLogDto?> RecordAsync(string studentId, string channel, TenantScope scope)
    {
        var student = await _db.Students.FindAsync(studentId);
        if (student is null || !scope.CanAccess(student.SchoolId))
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
        var today = _clock.Today;
        var (_, balance) = FeeBalance.DueToDate(charges, appliedByCharge, today);

        var sentBy = string.IsNullOrWhiteSpace(scope.Username) ? "system" : scope.Username;
        var how = channel == "Letter" ? "as a printed letter" : "via WhatsApp";
        var entry = await _auditLog.LogAsync(student.SchoolId, AuditTrail.StudentsTable, student.Id, Field, null, channel, sentBy,
            $"Fee reminder sent {how} (balance {AuditTrail.Money(balance)} due as of {IsoDate.ToText(today)})");

        return new ReminderLogDto(student.Id, channel, balance, today, entry.ChangedBy, entry.ChangedAt);
    }
}
