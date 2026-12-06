using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class AuditLogService
{
    private readonly SchoolFeeContext _db;

    public AuditLogService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<AuditLogEntryDto>> GetAuditLogEntriesAsync(TenantScope scope)
        => ScopedQuery(scope)
            .OrderByDescending(log => log.ChangedAt)
            .Select(ToDto)
            .ToListAsync();

    /// <summary>
    /// One page of the audit log, newest first. A SuperAdmin sees every school (including global entries with no school,
    /// such as SuperAdmin logins and failed logins for unknown usernames); everyone else only entries of their own school.
    /// <paramref name="table"/> and <paramref name="recordId"/> are optional exact-match filters.
    /// </summary>
    public async Task<PagedResult<AuditLogEntryDto>> GetAuditLogPageAsync(TenantScope scope, int? page, int? pageSize, string? table = null, string? recordId = null)
    {
        var (pageNumber, size) = PagedResult<AuditLogEntryDto>.Normalize(page, pageSize);
        var query = ScopedQuery(scope);
        if (!string.IsNullOrWhiteSpace(table))
        {
            var tableName = table.Trim();
            query = query.Where(log => log.TableName == tableName);
        }

        if (!string.IsNullOrWhiteSpace(recordId))
        {
            var id = recordId.Trim();
            query = query.Where(log => log.RecordId == id);
        }

        var total = await query.CountAsync();
        var items = await query
            // ChangedAt is an ISO-8601 round-trip string, so ordinal order is chronological; Id breaks ties deterministically.
            .OrderByDescending(log => log.ChangedAt)
            .ThenByDescending(log => log.Id)
            .Skip((pageNumber - 1) * size)
            .Take(size)
            .Select(ToDto)
            .ToListAsync();

        return new PagedResult<AuditLogEntryDto>(items, total, pageNumber, size);
    }

    /// <summary>
    /// Stages an audit entry on the shared DbContext without saving, so it is committed atomically with the caller's own
    /// changes by the caller's next SaveChanges. Never pass secrets (passwords, hashes, tokens) as values.
    /// </summary>
    public AuditLogEntry Add(string? schoolId, string tableName, string recordId, string? field, string? oldValue, string? newValue, string changedBy, string? reason)
    {
        var entry = new AuditLogEntry
        {
            SchoolId = schoolId ?? string.Empty,
            TableName = tableName,
            RecordId = recordId,
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            ChangedBy = string.IsNullOrWhiteSpace(changedBy) ? "System" : changedBy,
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = reason,
        };
        _db.AuditLogEntries.Add(entry);
        return entry;
    }

    /// <summary>Like <see cref="Add"/>, then saves immediately (also saving any other pending changes on the context).</summary>
    public async Task<AuditLogEntry> LogAsync(string? schoolId, string tableName, string recordId, string? field, string? oldValue, string? newValue, string changedBy, string? reason, CancellationToken cancellationToken = default)
    {
        var entry = Add(schoolId, tableName, recordId, field, oldValue, newValue, changedBy, reason);
        await _db.SaveChangesAsync(cancellationToken);
        return entry;
    }

    // Only a SuperAdmin may see audit logs across all schools; every other role only sees entries of its own school.
    // Global entries are stored with an empty school id, which never equals a real school, so they stay SuperAdmin-only.
    private IQueryable<AuditLogEntry> ScopedQuery(TenantScope scope)
        => scope.ApplySchool(_db.AuditLogEntries, log => log.SchoolId);

    private static readonly System.Linq.Expressions.Expression<Func<AuditLogEntry, AuditLogEntryDto>> ToDto =
        log => new AuditLogEntryDto(log.Id, log.SchoolId, log.TableName, log.RecordId, log.Field, log.OldValue, log.NewValue, log.ChangedBy, log.ChangedAt, log.Reason);
}
