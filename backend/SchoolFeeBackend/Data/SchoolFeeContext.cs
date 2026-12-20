using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Data;

public class SchoolFeeContext : DbContext
{
    /// <summary>A context with no tenant: the school filters hide every school-owned row (fail closed).</summary>
    public SchoolFeeContext(DbContextOptions<SchoolFeeContext> options) : this(options, FixedTenantContext.None)
    {
    }

    /// <param name="tenant">Whose rows the global query filters let through (request-scoped <see cref="HttpTenantContext"/> in the app).</param>
    public SchoolFeeContext(DbContextOptions<SchoolFeeContext> options, ITenantContext tenant) : base(options)
    {
        Tenant = tenant ?? throw new ArgumentNullException(nameof(tenant));
    }

    /// <summary>The tenant the global query filters and the automatic audit trail use.</summary>
    public ITenantContext Tenant { get; }

    /// <summary>Hints for the automatic audit trail (see <see cref="AuditSaveChangesInterceptor"/>).</summary>
    public AuditHints Audit { get; } = new();

    /// <summary>Audit rows staged by the interceptor for the SaveChanges in progress.</summary>
    internal List<AuditLogEntry> PendingAuditEntries { get; } = new();

    // Read by the global query filters on every query execution (EF Core parameterizes context members), so they follow
    // the tenant live: the DbContext may be created before the request is authenticated (JWT token validation).
    private bool FilterAllSchools => Tenant.IsAllSchools;

    private string? FilterSchoolId => Tenant.IsAllSchools ? null : Tenant.SchoolId;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // Registered here rather than in AddDbContext so every context gets it, however it was constructed.
        optionsBuilder.AddInterceptors(AuditSaveChangesInterceptor.Instance);
    }

    public DbSet<School> Schools => Set<School>();
    public DbSet<ClassRoom> ClassRooms => Set<ClassRoom>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<TransportFee> TransportFees => Set<TransportFee>();
    public DbSet<FeeStructure> FeeStructures => Set<FeeStructure>();
    public DbSet<ChargeType> ChargeTypes => Set<ChargeType>();
    public DbSet<ChargeRule> ChargeRules => Set<ChargeRule>();
    public DbSet<StudentCharge> StudentCharges => Set<StudentCharge>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<StudentDuplicateLog> StudentDuplicateLogs => Set<StudentDuplicateLog>();
    public DbSet<RevokedToken> RevokedTokens => Set<RevokedToken>();
    public DbSet<ReceiptCounter> ReceiptCounters => Set<ReceiptCounter>();
    public DbSet<AcademicYearRollover> AcademicYearRollovers => Set<AcademicYearRollover>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RotateSecurityStamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RotateSecurityStamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Invalidates every outstanding token of a user whose password, role or school changed, or who was deactivated,
    /// regardless of which code path made the change. Skipped when the caller already set a new stamp explicitly.
    /// </summary>
    private void RotateSecurityStamps()
    {
        foreach (var entry in ChangeTracker.Entries<AppUser>())
        {
            if (entry.State != EntityState.Modified || entry.Property(u => u.SecurityStamp).IsModified)
            {
                continue;
            }

            var active = entry.Property(u => u.Active);
            var deactivated = active.IsModified && (bool)active.OriginalValue! && !entry.Entity.Active;
            if (deactivated
                || IsChanged(entry.Property(u => u.Password))
                || IsChanged(entry.Property(u => u.Role))
                || IsChanged(entry.Property(u => u.SchoolId)))
            {
                entry.Entity.SecurityStamp = AppUser.NewSecurityStamp();
            }
        }
    }

    private static bool IsChanged<T>(Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry<AppUser, T> property)
        => property.IsModified && !Equals(property.OriginalValue, property.CurrentValue);

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<School>().HasKey(x => x.Id);
        builder.Entity<ClassRoom>().HasKey(x => x.Id);
        builder.Entity<Student>().HasKey(x => x.Id);
        builder.Entity<TransportFee>().HasKey(x => x.Id);
        builder.Entity<FeeStructure>().HasKey(x => x.Id);
        builder.Entity<ChargeType>().HasKey(x => x.Id);
        builder.Entity<ChargeRule>().HasKey(x => x.Id);
        builder.Entity<StudentCharge>().HasKey(x => x.Id);
        builder.Entity<StudentCharge>().Property(x => x.Date).HasColumnName("date");
        builder.Entity<StudentCharge>().Property(x => x.Description).HasColumnName("description");
        builder.Entity<StudentCharge>().Property(x => x.Remarks).HasColumnName("remarks");
        builder.Entity<StudentCharge>().Property(x => x.DueDate).HasColumnName("duedate");
        builder.Entity<StudentCharge>().Property(x => x.AcademicYear).HasColumnName("academicyear");
        builder.Entity<StudentCharge>().Property(x => x.Status).HasColumnName("status");
        builder.Entity<Payment>().HasKey(x => x.Id);
        builder.Entity<PaymentAllocation>().HasKey(x => x.Id);
        builder.Entity<AuditLogEntry>().HasKey(x => x.Id);
        builder.Entity<StudentDuplicateLog>().HasKey(x => x.Id);
        builder.Entity<AppUser>().HasKey(x => x.Id);
        builder.Entity<AppUser>().Property(x => x.Password).HasColumnName("password");
        builder.Entity<AppUser>().Property(x => x.Remarks).HasColumnName("remarks");

        builder.Entity<Payment>().HasMany(x => x.Allocations).WithOne().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Cascade);

        builder.Entity<AppUser>().HasIndex(x => x.Username).IsUnique();
        builder.Entity<AppUser>().Property(x => x.SecurityStamp).IsRequired();

        builder.Entity<RevokedToken>().HasKey(x => x.Jti);
        builder.Entity<RevokedToken>().HasIndex(x => x.ExpiresAt);

        // An allocation must point at a real charge, and a charge that payments were allocated to (even voided ones) can
        // never be deleted out from under them. In the database this FK is created by idempotent SQL in migration
        // SecurityStampRevokedTokensAndFks (skipped with a NOTICE if legacy orphan rows exist), not by AddForeignKey.
        builder.Entity<PaymentAllocation>()
            .HasOne<StudentCharge>()
            .WithMany()
            .HasForeignKey(x => x.StudentChargeId)
            .OnDelete(DeleteBehavior.Restrict);

        // Admission numbers are unique per school (StudentService validates this; the index enforces it under concurrency).
        builder.Entity<Student>().HasIndex(x => new { x.SchoolId, x.AdmissionNo }).IsUnique();

        // Lookup indexes for the hot student/payment joins. PaymentAllocations(PaymentId) is already indexed via its FK.
        builder.Entity<StudentCharge>().HasIndex(x => x.StudentId);
        builder.Entity<Payment>().HasIndex(x => x.StudentId);
        builder.Entity<PaymentAllocation>().HasIndex(x => x.StudentChargeId);

        // The audit history of one record (e.g. a student's profile History tab: ?table=students&recordId=...).
        builder.Entity<AuditLogEntry>().HasIndex(x => new { x.RecordId, x.TableName });

        // Diagnostic log only: deliberately no foreign keys, so it can never cascade into students or financial data.
        builder.Entity<StudentDuplicateLog>().HasIndex(x => new { x.SchoolId, x.AdmissionNo });

        // Money is rupees with paise: numeric(12,2) (up to 9,999,999,999.99). Services round with Money.Round before
        // saving, so the column never has to round a value itself.
        builder.Entity<StudentCharge>().Property(x => x.Amount).HasPrecision(12, 2);
        builder.Entity<Payment>().Property(x => x.AmountReceived).HasPrecision(12, 2);
        builder.Entity<Payment>().Property(x => x.ConcessionGiven).HasPrecision(12, 2);
        builder.Entity<PaymentAllocation>().Property(x => x.AmountApplied).HasPrecision(12, 2);
        builder.Entity<FeeStructure>().Property(x => x.MonthlyTuitionFee).HasPrecision(12, 2);
        builder.Entity<TransportFee>().Property(x => x.MonthlyFee).HasPrecision(12, 2);
        builder.Entity<ChargeRule>().Property(x => x.Amount).HasPrecision(12, 2);
        builder.Entity<Student>().Property(x => x.AdmissionFee).HasPrecision(12, 2);

        // Receipts: each school numbers its own receipts "{ReceiptPrefix}-{number:D5}" from its ReceiptCounters row.
        builder.Entity<School>().Property(x => x.ReceiptPrefix).IsRequired();
        builder.Entity<School>().HasIndex(x => x.ReceiptPrefix).IsUnique();
        builder.Entity<School>().ToTable(t => t.HasCheckConstraint("CK_Schools_ReceiptPrefix", "\"ReceiptPrefix\" ~ '^[A-Z0-9]{2,6}$'"));
        builder.Entity<ReceiptCounter>().HasKey(x => x.SchoolId);
        builder.Entity<ReceiptCounter>()
            .HasOne<School>()
            .WithMany()
            .HasForeignKey(x => x.SchoolId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Payment>().HasIndex(x => new { x.SchoolId, x.ReceiptNo }).IsUnique();

        // History of "start new academic year" runs: at most one run into each year per school.
        builder.Entity<AcademicYearRollover>().HasKey(x => x.Id);
        builder.Entity<AcademicYearRollover>().Property(x => x.OldDuesCarriedForward).HasPrecision(12, 2);
        builder.Entity<AcademicYearRollover>().HasIndex(x => new { x.SchoolId, x.ToYear }).IsUnique();
        builder.Entity<AcademicYearRollover>()
            .HasOne<School>()
            .WithMany()
            .HasForeignKey(x => x.SchoolId)
            .OnDelete(DeleteBehavior.Cascade);

        ConfigureTenantFilters(builder);
    }

    /// <summary>
    /// Tenant isolation as defence in depth: every school-owned entity is filtered to the current tenant's school (or all
    /// schools for a SuperAdmin), so a query that forgets its manual TenantScope filter still cannot return another
    /// school's rows. A null FilterSchoolId matches nothing (fail closed) - the explicit null check matters because EF
    /// would otherwise translate "SchoolId == null" into "SchoolId IS NULL" and show school-less rows (SuperAdmin users).
    /// Not filtered: ChargeTypes (shared by all schools) and RevokedTokens (global, keyed by token id).
    /// Code that legitimately needs every row (startup seeding, login, uniqueness checks) uses IgnoreQueryFilters()
    /// explicitly, with a comment saying why.
    /// </summary>
    private void ConfigureTenantFilters(ModelBuilder builder)
    {
        builder.Entity<School>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.Id == FilterSchoolId));
        builder.Entity<ClassRoom>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<Student>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<TransportFee>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<FeeStructure>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<ChargeRule>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<StudentCharge>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<Payment>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        // Allocations carry no school of their own: visible only through a payment that is itself visible.
        builder.Entity<PaymentAllocation>().HasQueryFilter(x => FilterAllSchools || Payments.Any(p => p.Id == x.PaymentId));
        // Global entries (SuperAdmin logins, unknown-username login failures) have an empty school id: SuperAdmin only.
        builder.Entity<AuditLogEntry>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<StudentDuplicateLog>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<ReceiptCounter>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        builder.Entity<AcademicYearRollover>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
        // SuperAdmin accounts (no school) are visible to SuperAdmins only.
        builder.Entity<AppUser>().HasQueryFilter(x => FilterAllSchools || (FilterSchoolId != null && x.SchoolId == FilterSchoolId));
    }
}
