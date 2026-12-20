using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SchoolFeeBackend.Data;

/// <summary>
/// Writes the audit trail automatically (see <see cref="AuditTrail"/>): just before SaveChanges runs, the audit rows for
/// the tracked changes are added to the same SaveChanges, so they are inserted in the same database transaction as the
/// change itself - the caller's explicit transaction (e.g. a payment under the ledger advisory lock) or SaveChanges' own
/// - and commit or roll back with it. If the save fails, the staged audit rows are detached again so a retry does not
/// write them twice. Stateless: one instance serves every context (registered in <see cref="SchoolFeeContext"/>).
/// </summary>
public sealed class AuditSaveChangesInterceptor : SaveChangesInterceptor
{
    public static AuditSaveChangesInterceptor Instance { get; } = new();

    private AuditSaveChangesInterceptor()
    {
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stage(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stage(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Completed(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Completed(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Failed(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Failed(eventData.Context);
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => Failed(eventData.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Failed(eventData.Context);
        return Task.CompletedTask;
    }

    private static void Stage(DbContext? context)
    {
        if (context is not SchoolFeeContext db) return;

        // Left over from an earlier failed save (normally already detached in Failed): never stage twice.
        DetachPending(db);
        var entries = AuditTrail.Collect(db);
        if (entries.Count == 0) return;

        db.AuditLogEntries.AddRange(entries);
        db.PendingAuditEntries.AddRange(entries);
    }

    private static void Completed(DbContext? context)
    {
        if (context is not SchoolFeeContext db) return;
        db.PendingAuditEntries.Clear();
        db.Audit.Clear();
    }

    private static void Failed(DbContext? context)
    {
        if (context is SchoolFeeContext db) DetachPending(db);
    }

    private static void DetachPending(SchoolFeeContext db)
    {
        foreach (var entry in db.PendingAuditEntries)
        {
            var tracked = db.Entry(entry);
            if (tracked.State == EntityState.Added) tracked.State = EntityState.Detached;
        }

        db.PendingAuditEntries.Clear();
    }
}
