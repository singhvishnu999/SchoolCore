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

        // Admission numbers are unique per school (StudentService validates this; the index enforces it under concurrency).
        builder.Entity<Student>().HasIndex(x => new { x.SchoolId, x.AdmissionNo }).IsUnique();

        // Lookup indexes for the hot student/payment joins. PaymentAllocations(PaymentId) is already indexed via its FK.
        builder.Entity<StudentCharge>().HasIndex(x => x.StudentId);
        builder.Entity<Payment>().HasIndex(x => x.StudentId);
        builder.Entity<PaymentAllocation>().HasIndex(x => x.StudentChargeId);

        // Diagnostic log only: deliberately no foreign keys, so it can never cascade into students or financial data.
        builder.Entity<StudentDuplicateLog>().HasIndex(x => new { x.SchoolId, x.AdmissionNo });

    }
}
