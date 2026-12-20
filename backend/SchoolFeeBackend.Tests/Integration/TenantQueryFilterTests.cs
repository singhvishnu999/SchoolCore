using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// SchoolFeeContext's global tenant filters (defence in depth behind the services' manual TenantScope checks): with no
/// manual school filter at all, a query through the context as an Admin of school A never returns school B's rows, for
/// every school-owned entity; a SuperAdmin sees every school; anything without a school (unauthenticated, no request, an
/// Admin token without a school claim) sees nothing. Own throwaway database holding two schools with one row of each
/// entity; the tenant comes from a real <see cref="HttpTenantContext"/> over a fake signed-in request.
/// </summary>
public sealed class TenantQueryFilterTests : IClassFixture<TenantQueryFilterTests.TwoSchools>
{
    private readonly TwoSchools _data;

    public TenantQueryFilterTests(TwoSchools data) => _data = data;

    public sealed class TwoSchools : IAsyncLifetime
    {
        private readonly TestDatabase _database = new();

        public DbContextOptions<SchoolFeeContext> Options { get; private set; } = default!;
        public Dictionary<string, string> PaymentSchool { get; } = new();
        public string SuperAdminUserId { get; } = "u-sa-" + Guid.NewGuid().ToString("N")[..8];

        public const string A = "sch-filter-a";
        public const string B = "sch-filter-b";

        public async Task InitializeAsync()
        {
            await _database.CreateAsync();
            Options = new DbContextOptionsBuilder<SchoolFeeContext>().UseNpgsql(_database.ConnectionString).Options;
            await using var db = new SchoolFeeContext(Options, FixedTenantContext.AllSchools);
            await db.Database.MigrateAsync();
            using (db.Audit.Suppress())
            {
                db.ChargeTypes.Add(new ChargeType { Id = "ct-filter", Name = "Filter test" });
                foreach (var school in new[] { A, B })
                {
                    AddSchool(db, school);
                }

                db.AppUsers.Add(new AppUser { Id = SuperAdminUserId, Username = SuperAdminUserId, Role = "SuperAdmin", SchoolId = null, Password = "$2a$11$notarealhash" });
                await db.SaveChangesAsync();
            }
        }

        private void AddSchool(SchoolFeeContext db, string school)
        {
            var suffix = school[^1..].ToUpperInvariant();
            db.Schools.Add(new School { Id = school, Name = $"Filter {suffix}", ReceiptPrefix = $"FLT{suffix}", AcademicYearStartMonth = 4, CurrentAcademicYear = "2026-27" });
            db.ClassRooms.Add(new ClassRoom { Id = $"cls-{school}", SchoolId = school, Name = "One", SortOrder = 1 });
            db.FeeStructures.Add(new FeeStructure { SchoolId = school, ClassId = $"cls-{school}", ClassName = "One", MonthlyTuitionFee = 100 });
            db.TransportFees.Add(new TransportFee { SchoolId = school, Area = "Route", MonthlyFee = 50 });
            db.ChargeRules.Add(new ChargeRule { SchoolId = school, ClassId = $"cls-{school}", ClassName = "One", ChargeTypeId = "ct-filter", ChargeTypeName = "Filter test", MonthIndex = 1, Amount = 10, AcademicYear = "2026-27" });
            var student = new Student { Id = $"stu-{school}", SchoolId = school, AdmissionNo = 1, Name = "Student", ClassId = $"cls-{school}", ClassName = "One" };
            db.Students.Add(student);
            var charge = new StudentCharge { Id = $"chg-{school}", SchoolId = school, StudentId = student.Id, ChargeTypeId = "ct-filter", ChargeTypeName = "Filter test", Amount = 100, DueDate = new DateOnly(2026, 4, 5), AcademicYear = "2026-27" };
            db.StudentCharges.Add(charge);
            var payment = new Payment
            {
                Id = $"pay-{school}", SchoolId = school, StudentId = student.Id, StudentName = "Student", AdmissionNo = 1, ClassName = "One",
                ReceiptNo = $"FLT{suffix}-00001", PaymentDate = new DateOnly(2026, 4, 6), AmountReceived = 100, Mode = "Cash", ReceivedBy = "test",
                Allocations = { new PaymentAllocation { Id = $"alloc-{school}", PaymentId = $"pay-{school}", StudentChargeId = charge.Id, ChargeTypeName = "Filter test", AmountApplied = 100 } },
            };
            db.Payments.Add(payment);
            PaymentSchool[payment.Id] = school;
            db.ReceiptCounters.Add(new ReceiptCounter { SchoolId = school, LastNumber = 1 });
            db.AuditLogEntries.Add(new AuditLogEntry { SchoolId = school, TableName = "students", RecordId = student.Id, ChangedBy = "test", ChangedAt = DateTime.UtcNow.ToString("o") });
            db.StudentDuplicateLogs.Add(new StudentDuplicateLog { SchoolId = school, AdmissionNo = 1, ErrorMessage = "dup" });
            db.AppUsers.Add(new AppUser { Id = $"usr-{school}", Username = $"admin-{school}", Role = "Admin", SchoolId = school, Password = "$2a$11$notarealhash" });
        }

        public async Task DisposeAsync() => await _database.DropAsync();
    }

    // ---------------------------------------------------------------- tenants (built like the app builds them)

    private static ITenantContext Request(ClaimsPrincipal? user)
    {
        var accessor = new HttpContextAccessor();
        if (user is not null) accessor.HttpContext = new DefaultHttpContext { User = user };
        return new HttpTenantContext(accessor);
    }

    private static ClaimsPrincipal SignedIn(string role, string? schoolId)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, "u-test"), new(ClaimTypes.Name, "tester") };
        if (schoolId is not null) claims.Add(new Claim("schoolId", schoolId));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private SchoolFeeContext As(ITenantContext tenant) => new(_data.Options, tenant);

    /// <summary>Every school-owned entity, queried with NO manual school filter, projected to the school each row belongs to.</summary>
    public static TheoryData<string> Entities() => new()
    {
        "Schools", "ClassRooms", "Students", "TransportFees", "FeeStructures", "ChargeRules", "StudentCharges", "Payments",
        "PaymentAllocations", "AuditLogEntries", "StudentDuplicateLogs", "ReceiptCounters", "AppUsers",
    };

    private async Task<List<string?>> OwnersAsync(SchoolFeeContext db, string entity) => entity switch
    {
        "Schools" => await db.Schools.Select(x => (string?)x.Id).ToListAsync(),
        "ClassRooms" => await db.ClassRooms.Select(x => (string?)x.SchoolId).ToListAsync(),
        "Students" => await db.Students.Select(x => (string?)x.SchoolId).ToListAsync(),
        "TransportFees" => await db.TransportFees.Select(x => (string?)x.SchoolId).ToListAsync(),
        "FeeStructures" => await db.FeeStructures.Select(x => (string?)x.SchoolId).ToListAsync(),
        "ChargeRules" => await db.ChargeRules.Select(x => (string?)x.SchoolId).ToListAsync(),
        "StudentCharges" => await db.StudentCharges.Select(x => (string?)x.SchoolId).ToListAsync(),
        "Payments" => await db.Payments.Select(x => (string?)x.SchoolId).ToListAsync(),
        "PaymentAllocations" => (await db.PaymentAllocations.Select(x => x.PaymentId).ToListAsync()).Select(id => (string?)_data.PaymentSchool[id]).ToList(),
        "AuditLogEntries" => await db.AuditLogEntries.Select(x => (string?)x.SchoolId).ToListAsync(),
        "StudentDuplicateLogs" => await db.StudentDuplicateLogs.Select(x => (string?)x.SchoolId).ToListAsync(),
        "ReceiptCounters" => await db.ReceiptCounters.Select(x => (string?)x.SchoolId).ToListAsync(),
        "AppUsers" => await db.AppUsers.Select(x => x.SchoolId).ToListAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(entity)),
    };

    [Theory]
    [MemberData(nameof(Entities))]
    public async Task Admin_of_school_A_never_sees_school_B_rows(string entity)
    {
        await using var db = As(Request(SignedIn("Admin", TwoSchools.A)));
        var owners = await OwnersAsync(db, entity);
        Assert.NotEmpty(owners);
        Assert.All(owners, owner => Assert.Equal(TwoSchools.A, owner));
    }

    [Theory]
    [MemberData(nameof(Entities))]
    public async Task Staff_of_school_B_only_sees_school_B_rows(string entity)
    {
        await using var db = As(Request(SignedIn("Staff", TwoSchools.B)));
        var owners = await OwnersAsync(db, entity);
        Assert.NotEmpty(owners);
        Assert.All(owners, owner => Assert.Equal(TwoSchools.B, owner));
    }

    [Theory]
    [MemberData(nameof(Entities))]
    public async Task SuperAdmin_sees_every_school(string entity)
    {
        await using var db = As(Request(SignedIn("SuperAdmin", null)));
        var owners = await OwnersAsync(db, entity);
        Assert.Contains(TwoSchools.A, owners);
        Assert.Contains(TwoSchools.B, owners);
    }

    [Theory]
    [MemberData(nameof(Entities))]
    public async Task Callers_without_a_school_see_nothing(string entity)
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        foreach (var tenant in new[]
                 {
                     Request(null),                                // no HTTP request (startup/background)
                     Request(anonymous),                           // unauthenticated request
                     Request(SignedIn("Admin", null)),             // authenticated non-SuperAdmin without a school
                     Request(SignedIn("Staff", "  ")),             // blank school claim
                     FixedTenantContext.None,
                 })
        {
            await using var db = As(tenant);
            Assert.Empty(await OwnersAsync(db, entity));
        }

        // The single-argument constructor (no tenant) is fail-closed too.
        await using var noTenant = new SchoolFeeContext(_data.Options);
        Assert.Empty(await OwnersAsync(noTenant, entity));
    }

    [Fact]
    public async Task Lookups_by_id_joins_and_includes_of_another_school_find_nothing()
    {
        await using var db = As(Request(SignedIn("Admin", TwoSchools.A)));

        Assert.Null(await db.Students.FindAsync($"stu-{TwoSchools.B}"));
        Assert.Null(await db.Payments.FindAsync($"pay-{TwoSchools.B}"));
        Assert.Null(await db.Schools.FindAsync(TwoSchools.B));
        Assert.Null(await db.AppUsers.FindAsync(_data.SuperAdminUserId)); // SuperAdmins (no school) are SuperAdmin-only
        Assert.NotNull(await db.Students.FindAsync($"stu-{TwoSchools.A}"));

        // Even a query that names school B explicitly gets nothing.
        Assert.False(await db.StudentCharges.AnyAsync(c => c.SchoolId == TwoSchools.B));
        Assert.Equal(new[] { $"alloc-{TwoSchools.A}" }, await db.Payments.SelectMany(p => p.Allocations).Select(a => a.Id).ToListAsync());
        Assert.Equal(new[] { $"alloc-{TwoSchools.A}" }, await db.Payments.Include(p => p.Allocations).SelectMany(p => p.Allocations.Select(a => a.Id)).ToListAsync());
        Assert.Empty(await db.PaymentAllocations.Where(a => a.PaymentId == $"pay-{TwoSchools.B}").ToListAsync());
        var joined = await db.Students.Join(db.StudentCharges, s => s.Id, c => c.StudentId, (s, c) => c.SchoolId).Distinct().ToListAsync();
        Assert.Equal(new[] { TwoSchools.A }, joined);

        // Global reference data is not school-owned.
        Assert.True(await db.ChargeTypes.AnyAsync(t => t.Id == "ct-filter"));

        // The deliberate escape hatch still sees everything.
        Assert.Equal(2, await db.Students.IgnoreQueryFilters().CountAsync(s => s.Id.StartsWith("stu-sch-filter-")));
    }

    [Fact]
    public async Task The_tenant_is_read_live_so_a_context_created_before_authentication_follows_the_user()
    {
        // The JWT validation hook resolves the DbContext before the request has a user.
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        await using var db = new SchoolFeeContext(_data.Options, new HttpTenantContext(accessor));
        Assert.Empty(await db.Students.ToListAsync());

        accessor.HttpContext.User = SignedIn("Admin", TwoSchools.B);
        Assert.Equal(new[] { TwoSchools.B }, await db.Students.Select(s => s.SchoolId).ToListAsync());

        accessor.HttpContext.User = SignedIn("SuperAdmin", null);
        Assert.Equal(2, await db.Students.CountAsync(s => s.Id.StartsWith("stu-sch-filter-")));
    }

    [Fact]
    public async Task A_pinned_tenant_overrides_the_request()
    {
        var tenant = new HttpTenantContext(new HttpContextAccessor());
        await using var db = new SchoolFeeContext(_data.Options, tenant);
        Assert.Empty(await db.Students.ToListAsync());

        tenant.UseFixed(FixedTenantContext.ForSchool(TwoSchools.A));
        Assert.Equal(new[] { TwoSchools.A }, await db.Students.Select(s => s.SchoolId).ToListAsync());
    }
}
