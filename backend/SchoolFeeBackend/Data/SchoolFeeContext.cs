using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Data;

public class SchoolFeeContext : DbContext
{
    public SchoolFeeContext(DbContextOptions<SchoolFeeContext> options) : base(options)
    {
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
    }
}
