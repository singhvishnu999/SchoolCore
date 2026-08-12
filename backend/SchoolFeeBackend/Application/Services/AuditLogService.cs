using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;

namespace SchoolFeeBackend.Application.Services;

public class AuditLogService
{
    private readonly SchoolFeeContext _db;

    public AuditLogService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<AuditLogEntryDto>> GetAuditLogEntriesAsync(string? requesterRole, string? requesterSchoolId)
        => _db.AuditLogEntries
            // Only a SuperAdmin may see audit logs across all schools.
            // All other roles (including Admin/Staff) will only see audit entries for their own school.
            .Where(log => requesterRole == "SuperAdmin" || log.SchoolId == requesterSchoolId)
            .OrderByDescending(log => log.ChangedAt)
            .Select(log => new AuditLogEntryDto(log.Id, log.SchoolId, log.TableName, log.RecordId, log.Field, log.OldValue, log.NewValue, log.ChangedBy, log.ChangedAt, log.Reason))
            .ToListAsync();
}
