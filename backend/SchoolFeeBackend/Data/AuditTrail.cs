using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Data;

/// <summary>
/// Per-DbContext hints for the automatic audit trail (<see cref="AuditSaveChangesInterceptor"/>). Services only need them
/// for business meaning the interceptor cannot infer from the changed rows. Cleared after every successful save.
/// </summary>
public sealed class AuditHints
{
    private readonly Dictionary<object, string> _reasons = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _skipped = new(ReferenceEqualityComparer.Instance);
    private int _suppressed;

    /// <summary>Uses <paramref name="reason"/> instead of the default reason for this entity's audit entries.</summary>
    public void SetReason(object entity, string reason) => _reasons[entity] = reason;

    /// <summary>
    /// No automatic entry for this entity's change in the next save: the caller writes its own entry that carries the
    /// business meaning (e.g. a payment void with its reason) or a summary covering it (charge regeneration).
    /// </summary>
    public void Skip(object entity) => _skipped.Add(entity);

    public void SkipRange(IEnumerable<object> entities)
    {
        foreach (var entity in entities) _skipped.Add(entity);
    }

    /// <summary>Turns automatic auditing off until disposed (seeding demo/bootstrap data, which was never audited).</summary>
    public IDisposable Suppress()
    {
        _suppressed++;
        return new Resume(this);
    }

    internal bool IsSuppressed => _suppressed > 0;

    internal bool IsSkipped(object entity) => _skipped.Contains(entity);

    internal string? ReasonFor(object entity) => _reasons.GetValueOrDefault(entity);

    internal void Clear()
    {
        _reasons.Clear();
        _skipped.Clear();
    }

    private sealed class Resume(AuditHints hints) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            hints._suppressed--;
        }
    }
}

/// <summary>
/// Turns the tracked inserts/updates/deletes of the audited entities into <see cref="AuditLogEntry"/> rows, in exactly
/// the format the services used to write by hand (and that the audit log page and the student History tab read):
/// tables "students", "student_charges", "payments", "AppUser"; money as 0.00, dates as yyyy-MM-dd, UTC ISO-8601
/// timestamps; ChangedBy is the signed-in username ("system" when there is none). Never records password hashes,
/// security stamps or tokens: only the fact that a password changed. Not audited: the audit log itself, revoked tokens,
/// receipt counters, duplicate-attempt logs, payment allocations (part of their payment) and reference data.
/// </summary>
internal static class AuditTrail
{
    public const string StudentsTable = "students";
    public const string ChargesTable = "student_charges";
    public const string PaymentsTable = "payments";
    public const string UsersTable = "AppUser";

    public static List<AuditLogEntry> Collect(SchoolFeeContext db)
    {
        var result = new List<AuditLogEntry>();
        if (db.Audit.IsSuppressed)
        {
            return result;
        }

        db.ChangeTracker.DetectChanges();
        var changed = db.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Where(e => e.Entity is Student or StudentCharge or Payment or AppUser)
            .Where(e => !db.Audit.IsSkipped(e.Entity))
            .ToList();
        if (changed.Count == 0)
        {
            return result;
        }

        var context = new Context(
            db.Audit,
            string.IsNullOrWhiteSpace(db.Tenant.Username) ? "system" : db.Tenant.Username,
            db.Tenant.UserId,
            DateTime.UtcNow.ToString("o"),
            result);

        // A student's generated charges (create) and its charges removed with it (delete) are covered by the student's
        // own entry ("... (12 charges generated)"), exactly as before.
        var chargesAddedByStudent = CountCharges(db, EntityState.Added);
        var chargesDeletedByStudent = CountCharges(db, EntityState.Deleted);
        var studentsAddedOrDeleted = db.ChangeTracker.Entries<Student>()
            .Where(e => e.State is EntityState.Added or EntityState.Deleted)
            .Select(e => e.Entity.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var entry in changed)
        {
            switch (entry.Entity)
            {
                case Student:
                    AuditStudent(context, entry, chargesAddedByStudent, chargesDeletedByStudent);
                    break;
                case StudentCharge charge:
                    if (entry.State is EntityState.Added or EntityState.Deleted && studentsAddedOrDeleted.Contains(charge.StudentId)) break;
                    AuditCharge(context, entry);
                    break;
                case Payment:
                    AuditPayment(context, entry);
                    break;
                case AppUser:
                    AuditUser(context, entry);
                    break;
            }
        }

        return result;
    }

    private sealed record Context(AuditHints Hints, string ChangedBy, string? ActorUserId, string ChangedAt, List<AuditLogEntry> Entries)
    {
        public void Add(string? schoolId, string table, string recordId, string? field, string? oldValue, string? newValue, string reason)
            => Entries.Add(new AuditLogEntry
            {
                SchoolId = schoolId ?? string.Empty,
                TableName = table,
                RecordId = recordId,
                Field = field,
                OldValue = oldValue,
                NewValue = newValue,
                ChangedBy = ChangedBy,
                ChangedAt = ChangedAt,
                Reason = reason,
            });
    }

    private static Dictionary<string, int> CountCharges(SchoolFeeContext db, EntityState state)
        => db.ChangeTracker.Entries<StudentCharge>()
            .Where(e => e.State == state)
            .GroupBy(e => e.Entity.StudentId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

    // ---------------------------------------------------------------- formatting

    internal static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string? Money(decimal? amount) => amount.HasValue ? Money(amount.Value) : null;

    private static string Flag(bool value) => value ? "true" : "false";

    private static T Original<T>(EntityEntry entry) where T : class => (T)entry.OriginalValues.ToObject();

    /// <summary>Adds one entry per changed field; null and "" count as equal (as the hand-written comparisons did).</summary>
    private static void AddFieldChanges(Context context, string? schoolId, string table, string recordId, Dictionary<string, string?> before, Dictionary<string, string?> after, string reason)
    {
        foreach (var (field, oldValue) in before)
        {
            var newValue = after[field];
            if (!string.Equals(oldValue ?? string.Empty, newValue ?? string.Empty, StringComparison.Ordinal))
            {
                context.Add(schoolId, table, recordId, field, oldValue, newValue, reason);
            }
        }
    }

    // ---------------------------------------------------------------- students

    private static void AuditStudent(Context context, EntityEntry entry, Dictionary<string, int> chargesAdded, Dictionary<string, int> chargesDeleted)
    {
        var student = (Student)entry.Entity;
        var reason = context.Hints.ReasonFor(student);
        switch (entry.State)
        {
            case EntityState.Added:
                context.Add(student.SchoolId, StudentsTable, student.Id, "student", null, Describe(student),
                    $"{reason ?? "Student created"} ({chargesAdded.GetValueOrDefault(student.Id)} charges generated)");
                break;
            case EntityState.Deleted:
                var deleted = Original<Student>(entry);
                context.Add(deleted.SchoolId, StudentsTable, deleted.Id, "student", Describe(deleted), null,
                    $"{reason ?? "Student deleted"} ({chargesDeleted.GetValueOrDefault(deleted.Id)} charges removed)");
                break;
            case EntityState.Modified:
                AddFieldChanges(context, student.SchoolId, StudentsTable, student.Id, StudentValues(Original<Student>(entry)), StudentValues(student), reason ?? "Student updated");
                break;
        }
    }

    private static string Describe(Student s) => $"#{s.AdmissionNo} {s.Name} ({s.ClassName})";

    // Field names are the snake_case keys the History tab has always shown.
    private static Dictionary<string, string?> StudentValues(Student s) => new()
    {
        ["admission_no"] = s.AdmissionNo.ToString(CultureInfo.InvariantCulture),
        ["name"] = s.Name,
        ["class"] = s.ClassName,
        ["status"] = s.Status,
        ["transport_opted"] = Flag(s.TransportOpted),
        ["transport_area"] = s.TransportArea,
        ["father_name"] = s.FatherName,
        ["mother_name"] = s.MotherName,
        ["dob"] = IsoDate.ToText(s.Dob),
        ["gender"] = s.Gender,
        ["contact_no"] = s.ContactNo,
        ["address"] = s.Address,
        ["village"] = s.Village,
        ["admission_fee"] = Money(s.AdmissionFee),
        ["admission_date"] = IsoDate.ToText(s.AdmissionDate),
        ["previous_school"] = s.PreviousSchool,
        ["tc_number"] = s.TcNumber,
        ["birth_certificate_submitted"] = Flag(s.BirthCertificateSubmitted),
        ["aadhaar_submitted"] = Flag(s.AadhaarSubmitted),
        ["remarks"] = s.Remarks,
    };

    // ---------------------------------------------------------------- student charges

    private static void AuditCharge(Context context, EntityEntry entry)
    {
        var charge = (StudentCharge)entry.Entity;
        var reason = context.Hints.ReasonFor(charge);
        switch (entry.State)
        {
            case EntityState.Added:
                context.Add(charge.SchoolId, ChargesTable, charge.Id, "amount", null, Money(charge.Amount), reason ?? "Manual student charge added");
                break;
            case EntityState.Deleted:
                var deleted = Original<StudentCharge>(entry);
                context.Add(deleted.SchoolId, ChargesTable, deleted.Id, "amount", Money(deleted.Amount), null,
                    reason ?? $"Student charge deleted ({deleted.ChargeTypeName}, due {IsoDate.ToText(deleted.DueDate)})");
                break;
            case EntityState.Modified:
                AddFieldChanges(context, charge.SchoolId, ChargesTable, charge.Id, ChargeValues(Original<StudentCharge>(entry)), ChargeValues(charge), reason ?? "Student charge updated");
                break;
        }
    }

    private static Dictionary<string, string?> ChargeValues(StudentCharge c) => new()
    {
        ["amount"] = Money(c.Amount),
        ["due_date"] = IsoDate.ToText(c.DueDate),
        ["date"] = IsoDate.ToText(c.Date),
        ["description"] = c.Description,
        ["remarks"] = c.Remarks,
        ["status"] = c.Status,
    };

    // ---------------------------------------------------------------- payments

    private static void AuditPayment(Context context, EntityEntry entry)
    {
        var payment = (Payment)entry.Entity;
        var reason = context.Hints.ReasonFor(payment);
        switch (entry.State)
        {
            case EntityState.Added:
                context.Add(payment.SchoolId, PaymentsTable, payment.Id, "amount_received", null, Money(payment.AmountReceived), reason ?? "Fee collection entry");
                break;
            case EntityState.Deleted:
                var deleted = Original<Payment>(entry);
                context.Add(deleted.SchoolId, PaymentsTable, deleted.Id, "amount_received", Money(deleted.AmountReceived), null, reason ?? $"Payment deleted ({deleted.ReceiptNo})");
                break;
            case EntityState.Modified:
                var before = Original<Payment>(entry);
                AddFieldChanges(context, payment.SchoolId, PaymentsTable, payment.Id,
                    new() { ["status"] = before.Status, ["remarks"] = before.Remarks },
                    new() { ["status"] = payment.Status, ["remarks"] = payment.Remarks },
                    reason ?? "Payment updated");
                break;
        }
    }

    // ---------------------------------------------------------------- users

    private static void AuditUser(Context context, EntityEntry entry)
    {
        var user = (AppUser)entry.Entity;
        var reason = context.Hints.ReasonFor(user);
        switch (entry.State)
        {
            case EntityState.Added:
                context.Add(user.SchoolId, UsersTable, user.Id, "Created", null, user.Username, reason ?? "User created");
                break;
            case EntityState.Deleted:
                var deleted = Original<AppUser>(entry);
                context.Add(deleted.SchoolId, UsersTable, deleted.Id, "Deleted", deleted.Username, null, reason ?? "User deleted");
                break;
            case EntityState.Modified:
                AuditUserChanges(context, entry, user, reason);
                break;
        }
    }

    private static void AuditUserChanges(Context context, EntityEntry entry, AppUser user, string? reason)
    {
        // Read property by property: never materialize or compare more than needed around the password hash.
        string? OriginalText(string property) => (string?)entry.Property(property).OriginalValue;

        var oldRole = OriginalText(nameof(AppUser.Role));
        if (!string.Equals(oldRole, user.Role, StringComparison.Ordinal))
        {
            context.Add(user.SchoolId, UsersTable, user.Id, "Role", oldRole, user.Role, reason ?? "User role changed");
        }

        var oldSchoolId = OriginalText(nameof(AppUser.SchoolId));
        if (!string.Equals(oldSchoolId, user.SchoolId, StringComparison.Ordinal))
        {
            // A move between two schools names both of them, so neither school's Admin may see it: SuperAdmin-only.
            var entrySchoolId = oldSchoolId is not null && user.SchoolId is not null ? string.Empty : user.SchoolId;
            context.Add(entrySchoolId, UsersTable, user.Id, "SchoolId", oldSchoolId, user.SchoolId, reason ?? "User school changed");
        }

        var oldRemarks = OriginalText(nameof(AppUser.Remarks));
        if (!string.Equals(oldRemarks, user.Remarks, StringComparison.Ordinal))
        {
            context.Add(user.SchoolId, UsersTable, user.Id, "Remarks", oldRemarks, user.Remarks, reason ?? "User remarks changed");
        }

        var oldActive = (bool)entry.Property(nameof(AppUser.Active)).OriginalValue!;
        if (oldActive != user.Active)
        {
            context.Add(user.SchoolId, UsersTable, user.Id, "Active", oldActive.ToString(), user.Active.ToString(), reason ?? "User activation changed");
        }

        // Only the fact of the change is recorded: never the password, its hash, the security stamp or any token.
        if (!string.Equals(OriginalText(nameof(AppUser.Password)), user.Password, StringComparison.Ordinal))
        {
            var byTheUser = context.ActorUserId is not null && string.Equals(context.ActorUserId, user.Id, StringComparison.Ordinal);
            context.Add(user.SchoolId, UsersTable, user.Id, "Password", null, null,
                reason ?? (byTheUser ? "Password changed by the user" : "Password reset by an administrator"));
        }

        // LastLogin (covered by the LoginSuccess entry) and SecurityStamp (a secret) are deliberately not audited.
    }
}
