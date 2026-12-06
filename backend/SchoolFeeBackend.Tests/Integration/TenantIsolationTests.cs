using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Strict multi-school isolation: two freshly created schools (A and B), each with its own Admin, Staff, class, fee
/// structure, transport fee, charge rule, and a student with charges and a payment (with a concession). Admin-A and
/// Staff-A must not see or change anything of school B, even with crafted ids/school ids; a SuperAdmin sees both.
/// Documented statuses: a record of another school addressed by id answers 404 (like an unknown id); a body reference to
/// another school's class answers 400 (like an unknown class); an explicit foreign schoolId parameter answers 403;
/// an endpoint the role may never use answers 403 regardless of the id.
/// </summary>
[Collection(ApiCollection.Name)]
public class TenantIsolationTests
{
    private readonly ApiFactory _factory;

    public TenantIsolationTests(ApiFactory factory) => _factory = factory;

    // ---------------------------------------------------------------- fixture: two schools, built once per test run

    public sealed record SchoolWorld(
        string SchoolId,
        string ClassId,
        string ClassName,
        string FeeStructureId,
        string TransportFeeId,
        string TransportArea,
        string ChargeRuleId,
        string StudentId,
        int StudentAdmissionNo,
        string ChargeId,
        string PaymentId,
        TestUser Admin,
        TestUser Staff);

    public sealed record World(SchoolWorld A, SchoolWorld B, HttpClient AdminA, HttpClient StaffA);

    private static readonly SemaphoreSlim WorldLock = new(1, 1);
    private static (ApiFactory Factory, World World)? _world;

    private async Task<World> WorldAsync()
    {
        await WorldLock.WaitAsync();
        try
        {
            if (_world is { } cached && ReferenceEquals(cached.Factory, _factory))
            {
                return cached.World;
            }

            var a = await CreateSchoolWorldAsync("A");
            var b = await CreateSchoolWorldAsync("B");
            var adminA = await _factory.LoginClientAsync(a.Admin.Username, a.Admin.Password);
            var staffA = await _factory.LoginClientAsync(a.Staff.Username, a.Staff.Password);
            // School B's Admin and the SuperAdmin have signed in, so login audit rows exist for both.
            (await _factory.LoginClientAsync(b.Admin.Username, b.Admin.Password)).Dispose();
            var world = new World(a, b, adminA, staffA);
            _world = (_factory, world);
            return world;
        }
        finally
        {
            WorldLock.Release();
        }
    }

    private async Task<SchoolWorld> CreateSchoolWorldAsync(string label)
    {
        var sa = _factory.SuperAdmin;
        var token = Guid.NewGuid().ToString("N")[..8];

        var schoolResponse = await sa.PostAsJsonAsync("/api/schools", AuthorizationTests.SchoolBody($"Isolation {label} {token}"));
        await AssertStatusAsync(schoolResponse, HttpStatusCode.Created);
        var schoolId = (await ReadJsonAsync(schoolResponse)).GetProperty("id").GetString()!;

        var className = $"Iso {label} Class {token}";
        var classResponse = await sa.PostAsJsonAsync("/api/students/classes", new { name = className, sortOrder = 1, schoolId });
        await AssertStatusAsync(classResponse, HttpStatusCode.Created);
        var classId = (await ReadJsonAsync(classResponse)).GetProperty("id").GetString()!;

        var admin = await CreateUserAsync(sa, "Admin", schoolId);
        var staff = await CreateUserAsync(sa, "Staff", schoolId);

        var feeStructure = await StudentTestSupport.CreateFeeStructureAsync(sa, classId, 1000, schoolId);

        var area = $"Route {label} {token}";
        var transportResponse = await sa.PostAsJsonAsync("/api/transport-fees", new { area, monthlyFee = 300, schoolId });
        await AssertStatusAsync(transportResponse, HttpStatusCode.Created);
        var transportFeeId = (await ReadJsonAsync(transportResponse)).GetProperty("id").GetString()!;

        var ruleResponse = await sa.PostAsJsonAsync("/api/charge-rules", RuleBody(classId, className, schoolId));
        await AssertStatusAsync(ruleResponse, HttpStatusCode.Created);
        var ruleId = (await ReadJsonAsync(ruleResponse)).GetProperty("id").GetString()!;

        var (studentId, admissionNo) = await StudentTestSupport.CreateTestStudentAsync(sa, classId, $"Iso {label} Student {token}", transportOpted: true, transportArea: area, schoolId: schoolId);
        var charge = await AddChargeAsync(sa, studentId, 250, Today());
        var payment = await CreatePaymentAsync(sa, studentId, 500, concession: 50);

        return new SchoolWorld(schoolId, classId, className, feeStructure.GetProperty("id").GetString()!, transportFeeId, area, ruleId,
            studentId, admissionNo, charge.GetProperty("id").GetString()!, payment.GetProperty("id").GetString()!, admin, staff);
    }

    private static object RuleBody(string? classId, string className, string? schoolId = null, decimal amount = 75) => new
    {
        schoolId,
        classId,
        className,
        chargeTypeId = "ct-exam",
        chargeTypeName = "Exam Fee",
        monthIndex = 3,
        amount,
        mandatory = true,
        remarks = "Isolation rule",
        academicYear = "2026-27",
    };

    private static HttpClient Actor(World world, string role) => role == "Admin" ? world.AdminA : world.StaffA;

    /// <summary>Staff are refused Admin-only endpoints by role (403, independent of the id); otherwise the isolation status applies.</summary>
    private static HttpStatusCode Expected(string role, bool adminOnly, HttpStatusCode isolationStatus)
        => role == "Staff" && adminOnly ? HttpStatusCode.Forbidden : isolationStatus;

    private static void AssertStatus(HttpResponseMessage response, HttpStatusCode expected, string what)
        => Assert.True(response.StatusCode == expected,
            $"{what}: expected {(int)expected} {expected} but got {(int)response.StatusCode} {response.StatusCode} ({response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery})");

    /// <summary>Everything stored for school B (rows and the values a cross-school call could change), as one string.</summary>
    private Task<string> FingerprintAsync(SchoolWorld school) => _factory.WithDbAsync(async db =>
    {
        var id = school.SchoolId;
        var parts = new List<object>
        {
            await db.Schools.AsNoTracking().Where(s => s.Id == id).Select(s => new { s.Name, s.Address, s.Status, s.CurrentAcademicYear, s.AcademicYearStartMonth }).ToListAsync(),
            await db.ClassRooms.AsNoTracking().Where(c => c.SchoolId == id).OrderBy(c => c.Id).Select(c => new { c.Id, c.Name, c.SortOrder }).ToListAsync(),
            await db.Students.AsNoTracking().Where(s => s.SchoolId == id || s.Id == school.StudentId).OrderBy(s => s.Id).Select(s => new { s.Id, s.SchoolId, s.Name, s.AdmissionNo, s.ClassId, s.Status, s.TransportArea }).ToListAsync(),
            await db.StudentCharges.AsNoTracking().Where(c => c.SchoolId == id || c.StudentId == school.StudentId).OrderBy(c => c.Id).Select(c => new { c.Id, c.SchoolId, c.Amount, c.DueDate, c.Status, c.Description }).ToListAsync(),
            await db.Payments.AsNoTracking().Where(p => p.SchoolId == id || p.StudentId == school.StudentId).OrderBy(p => p.Id).Select(p => new { p.Id, p.SchoolId, p.Status, p.AmountReceived, p.ConcessionGiven }).ToListAsync(),
            await db.FeeStructures.AsNoTracking().Where(f => f.SchoolId == id || f.ClassId == school.ClassId).OrderBy(f => f.Id).Select(f => new { f.Id, f.SchoolId, f.ClassId, f.MonthlyTuitionFee }).ToListAsync(),
            await db.TransportFees.AsNoTracking().Where(t => t.SchoolId == id).OrderBy(t => t.Id).Select(t => new { t.Id, t.Area, t.MonthlyFee }).ToListAsync(),
            await db.ChargeRules.AsNoTracking().Where(r => r.SchoolId == id || r.ClassId == school.ClassId).OrderBy(r => r.Id).Select(r => new { r.Id, r.SchoolId, r.ClassId, r.Amount, r.MonthIndex }).ToListAsync(),
            await db.AppUsers.AsNoTracking().Where(u => u.SchoolId == id).OrderBy(u => u.Id).Select(u => new { u.Id, u.Username, u.Role, u.Active, u.Remarks, u.Password, u.SecurityStamp }).ToListAsync(),
        };
        return JsonSerializer.Serialize(parts);
    });

    private static List<string> Ids(JsonElement array) => array.EnumerateArray().Select(e => e.GetProperty("id").GetString()!).ToList();

    private static async Task<JsonElement> OkJsonAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    private static void AssertOnlySchool(JsonElement array, string schoolId, string what)
        => Assert.All(array.EnumerateArray(), e => Assert.True(e.GetProperty("schoolId").GetString() == schoolId, $"{what}: found a row of school {e.GetProperty("schoolId").GetString()}"));

    // ---------------------------------------------------------------- lists

    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    public async Task Lists_never_contain_another_schools_records(string role)
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);
        var client = Actor(world, role);

        var students = await OkJsonAsync(client, "/api/students");
        Assert.Contains(a.StudentId, Ids(students));
        Assert.DoesNotContain(b.StudentId, Ids(students));
        AssertOnlySchool(students, a.SchoolId, "students");

        var page = await OkJsonAsync(client, "/api/students?page=1&pageSize=200");
        Assert.DoesNotContain(b.StudentId, Ids(page.GetProperty("items")));
        AssertOnlySchool(page.GetProperty("items"), a.SchoolId, "students page");
        Assert.Equal(students.GetArrayLength(), page.GetProperty("total").GetInt32());

        // Searching for B's student by name or admission number finds nothing.
        Assert.Empty(Ids(await OkJsonAsync(client, $"/api/students?search={Uri.EscapeDataString("Iso B Student")}")));
        Assert.DoesNotContain(b.StudentId, Ids(await OkJsonAsync(client, $"/api/students?search={b.StudentAdmissionNo}")));
        // Filtering by B's class id yields nothing either.
        Assert.Empty(Ids(await OkJsonAsync(client, $"/api/students?classId={b.ClassId}")));

        var classes = await OkJsonAsync(client, "/api/students/classes");
        Assert.Contains(a.ClassId, Ids(classes));
        Assert.DoesNotContain(b.ClassId, Ids(classes));
        AssertOnlySchool(classes, a.SchoolId, "classes");

        var schools = await OkJsonAsync(client, "/api/schools");
        Assert.Equal(new[] { a.SchoolId }, Ids(schools));

        var feeStructures = await OkJsonAsync(client, "/api/fee-structures");
        Assert.Contains(a.FeeStructureId, Ids(feeStructures));
        Assert.DoesNotContain(b.FeeStructureId, Ids(feeStructures));
        AssertOnlySchool(feeStructures, a.SchoolId, "fee structures");

        var transportFees = await OkJsonAsync(client, "/api/transport-fees");
        Assert.Contains(a.TransportFeeId, Ids(transportFees));
        Assert.DoesNotContain(b.TransportFeeId, Ids(transportFees));
        AssertOnlySchool(transportFees, a.SchoolId, "transport fees");

        var rules = await OkJsonAsync(client, "/api/charge-rules");
        Assert.Contains(a.ChargeRuleId, Ids(rules));
        Assert.DoesNotContain(b.ChargeRuleId, Ids(rules));
        AssertOnlySchool(rules, a.SchoolId, "charge rules");

        // Charge types are global: readable by everyone.
        await OkJsonAsync(client, "/api/charge-types");
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    public async Task Dashboards_cover_only_the_actors_school(string role)
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);
        var client = Actor(world, role);

        var defaulters = await OkJsonAsync(client, "/api/dashboards/defaulters");
        Assert.DoesNotContain(defaulters.EnumerateArray(), d => d.GetProperty("studentId").GetString() == b.StudentId);
        var schoolAStudents = await _factory.WithDbAsync(db => db.Students.Where(s => s.SchoolId == a.SchoolId).Select(s => s.Id).ToListAsync());
        Assert.All(defaulters.EnumerateArray(), d => Assert.Contains(d.GetProperty("studentId").GetString(), schoolAStudents));

        var concessions = await OkJsonAsync(client, "/api/dashboards/concessions");
        Assert.Contains(a.PaymentId, Ids(concessions));
        Assert.DoesNotContain(b.PaymentId, Ids(concessions));

        // The executive totals are exactly school A's (what a SuperAdmin sees when filtering to A).
        var executive = await OkJsonAsync(client, "/api/dashboards/executive");
        var superAdminA = await OkJsonAsync(_factory.SuperAdmin, $"/api/dashboards/executive?schoolId={a.SchoolId}");
        Assert.Equal(superAdminA.GetRawText(), executive.GetRawText());
        Assert.Equal(1, executive.GetProperty("studentCount").GetInt32());

        // Own school id is accepted; another school's id is refused.
        await OkJsonAsync(client, $"/api/dashboards/executive?schoolId={a.SchoolId}");
        foreach (var path in new[] { "executive", "defaulters", "concessions" })
        {
            AssertStatus(await client.GetAsync($"/api/dashboards/{path}?schoolId={b.SchoolId}"), HttpStatusCode.Forbidden, $"dashboard {path} for school B");
        }
    }

    [Fact]
    public async Task Admin_lists_only_own_school_users_and_never_SuperAdmins()
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);

        var users = await OkJsonAsync(world.AdminA, "/api/users");
        var usernames = users.EnumerateArray().Select(u => u.GetProperty("username").GetString()).ToList();
        Assert.Contains(a.Admin.Username, usernames);
        Assert.Contains(a.Staff.Username, usernames);
        Assert.DoesNotContain(b.Admin.Username, usernames);
        Assert.DoesNotContain(b.Staff.Username, usernames);
        Assert.DoesNotContain(ApiFactory.SuperAdminUser, usernames);
        Assert.DoesNotContain(users.EnumerateArray(), u => u.GetProperty("role").GetString() == "SuperAdmin");
        AssertOnlySchool(users, a.SchoolId, "users");

        AssertStatus(await world.StaffA.GetAsync("/api/users"), HttpStatusCode.Forbidden, "Staff lists users");
    }

    [Fact]
    public async Task Admin_audit_log_holds_only_own_school_entries_and_no_global_or_other_school_logins()
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);
        var superAdminId = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Username == ApiFactory.SuperAdminUser).Select(u => u.Id).SingleAsync());

        var all = await OkJsonAsync(world.AdminA, "/api/audit-log?pageSize=200");
        AssertOnlySchool(all.GetProperty("items"), a.SchoolId, "audit log");

        // Records of school B (student, payment, users and B's Admin login) and the SuperAdmin's logins are invisible.
        foreach (var recordId in new[] { b.StudentId, b.PaymentId, b.Admin.Id, b.Staff.Id, superAdminId })
        {
            var filtered = await OkJsonAsync(world.AdminA, $"/api/audit-log?recordId={recordId}");
            Assert.Equal(0, filtered.GetProperty("total").GetInt32());
        }

        // ...while A's own records (including Admin-A's own login) are there.
        var ownLogin = await OkJsonAsync(world.AdminA, $"/api/audit-log?recordId={a.Admin.Id}&pageSize=200");
        Assert.Contains(ownLogin.GetProperty("items").EnumerateArray(), i => i.GetProperty("field").GetString() == "LoginSuccess");
        Assert.True((await OkJsonAsync(world.AdminA, $"/api/audit-log?recordId={a.StudentId}")).GetProperty("total").GetInt32() > 0);

        AssertStatus(await world.AdminA.GetAsync($"/api/audit-log?schoolId={b.SchoolId}"), HttpStatusCode.Forbidden, "audit log of school B");
        await OkJsonAsync(world.AdminA, $"/api/audit-log?schoolId={a.SchoolId}");
        AssertStatus(await world.StaffA.GetAsync("/api/audit-log"), HttpStatusCode.Forbidden, "Staff reads audit log");

        // The SuperAdmin sees B's Admin login and their own logins.
        var bLogin = await OkJsonAsync(_factory.SuperAdmin, $"/api/audit-log?recordId={b.Admin.Id}&pageSize=200");
        Assert.Contains(bLogin.GetProperty("items").EnumerateArray(), i => i.GetProperty("field").GetString() == "LoginSuccess");
        Assert.True((await OkJsonAsync(_factory.SuperAdmin, $"/api/audit-log?recordId={superAdminId}")).GetProperty("total").GetInt32() > 0);
    }

    // ---------------------------------------------------------------- by-id reads

    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    public async Task Reading_another_schools_records_by_id_is_404(string role)
    {
        var world = await WorldAsync();
        var b = world.B;
        var client = Actor(world, role);

        foreach (var url in new[]
        {
            $"/api/students/{b.StudentId}",
            $"/api/students/{b.StudentId}/ledger",
            $"/api/students/{b.StudentId}/fee-status",
            $"/api/payments/{b.PaymentId}",
            $"/api/schools/{b.SchoolId}",
        })
        {
            AssertStatus(await client.GetAsync(url), HttpStatusCode.NotFound, $"GET {url}");
        }

        // Positive control: the same reads on school A's records work.
        var a = world.A;
        foreach (var url in new[]
        {
            $"/api/students/{a.StudentId}",
            $"/api/students/{a.StudentId}/ledger",
            $"/api/students/{a.StudentId}/fee-status",
            $"/api/payments/{a.PaymentId}",
            $"/api/schools/{a.SchoolId}",
        })
        {
            AssertStatus(await client.GetAsync(url), HttpStatusCode.OK, $"GET {url}");
        }
    }

    // ---------------------------------------------------------------- by-id changes

    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    public async Task Changing_another_schools_records_by_id_is_404_and_changes_nothing(string role)
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);
        var client = Actor(world, role);
        var before = await FingerprintAsync(b);
        var nf = HttpStatusCode.NotFound;

        var calls = new (string What, bool AdminOnly, HttpStatusCode Status, Func<Task<HttpResponseMessage>> Call)[]
        {
            ("update student", false, nf, () => client.PutAsJsonAsync($"/api/students/{b.StudentId}", StudentTestSupport.TestStudentBody(b.StudentAdmissionNo, b.ClassId, "Hijacked"))),
            ("delete student", true, nf, () => client.DeleteAsync($"/api/students/{b.StudentId}")),
            ("add charge", false, nf, () => client.PostAsJsonAsync($"/api/students/{b.StudentId}/charges", new { chargeTypeId = "ct-books", chargeTypeName = "Books", description = "Hijack", amount = 1, dueDate = Today() })),
            ("update charge", true, nf, () => client.PutAsJsonAsync($"/api/students/{b.StudentId}/charges/{b.ChargeId}", new { description = "Hijacked", amount = 1, dueDate = Today() })),
            ("update charge via own student", true, nf, () => client.PutAsJsonAsync($"/api/students/{a.StudentId}/charges/{b.ChargeId}", new { description = "Hijacked", amount = 1, dueDate = Today() })),
            ("delete charge", true, nf, () => client.DeleteAsync($"/api/students/{b.StudentId}/charges/{b.ChargeId}")),
            ("delete charge via own student", true, nf, () => client.DeleteAsync($"/api/students/{a.StudentId}/charges/{b.ChargeId}")),
            ("create payment", false, nf, () => PostPaymentAsync(client, b.StudentId, 10)),
            ("void payment", true, nf, () => client.PostAsJsonAsync($"/api/payments/{b.PaymentId}/void", new { reason = "Cross-school void", changedBy = "x" })),
            ("update class", true, nf, () => client.PutAsJsonAsync($"/api/students/classes/{b.ClassId}", new { name = "Hijacked", sortOrder = 9 })),
            ("delete class", true, nf, () => client.DeleteAsync($"/api/students/classes/{b.ClassId}")),
            ("update school", false, nf, () => client.PutAsJsonAsync($"/api/schools/{b.SchoolId}", AuthorizationTests.SchoolBody("Hijacked School"))),
            // Deleting schools is SuperAdmin-only and refused before the id is looked up.
            ("delete school", false, HttpStatusCode.Forbidden, () => client.DeleteAsync($"/api/schools/{b.SchoolId}")),
            ("update fee structure", true, nf, () => client.PutAsJsonAsync($"/api/fee-structures/{b.FeeStructureId}", new { classId = b.ClassId, className = "x", monthlyTuitionFee = 1 })),
            ("delete fee structure", true, nf, () => client.DeleteAsync($"/api/fee-structures/{b.FeeStructureId}")),
            ("update transport fee", true, nf, () => client.PutAsJsonAsync($"/api/transport-fees/{b.TransportFeeId}", new { area = "Hijacked", monthlyFee = 1 })),
            ("update charge rule", true, nf, () => client.PutAsJsonAsync($"/api/charge-rules/{b.ChargeRuleId}", RuleBody(null, "All", amount: 1))),
            ("delete charge rule", true, nf, () => client.DeleteAsync($"/api/charge-rules/{b.ChargeRuleId}")),
            ("update user", true, nf, () => client.PutAsJsonAsync($"/api/users/{b.Staff.Id}", new { role = "Staff", schoolId = (string?)null, remarks = "Hijacked" })),
            ("update user into own school", true, nf, () => client.PutAsJsonAsync($"/api/users/{b.Staff.Id}", new { role = "Staff", schoolId = a.SchoolId, remarks = "Hijacked" })),
            ("update Admin user", true, nf, () => client.PutAsJsonAsync($"/api/users/{b.Admin.Id}", new { role = "Admin", schoolId = b.SchoolId, remarks = "Hijacked" })),
            ("reset password", true, nf, () => client.PostAsJsonAsync($"/api/users/{b.Staff.Id}/reset-password", new { newPassword = "Hijack#Pass123" })),
            ("deactivate user", true, nf, () => client.PostAsJsonAsync($"/api/users/{b.Admin.Id}/active", new { active = false })),
            ("delete user", true, nf, () => client.DeleteAsync($"/api/users/{b.Staff.Id}")),
        };

        foreach (var (what, adminOnly, status, call) in calls)
        {
            AssertStatus(await call(), Expected(role, adminOnly, status), what);
        }

        Assert.Equal(before, await FingerprintAsync(b));
        // B's users can still sign in with their original passwords.
        (await _factory.LoginClientAsync(b.Staff.Username, b.Staff.Password)).Dispose();
    }

    // ---------------------------------------------------------------- cross-school references and explicit school ids

    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    public async Task Create_and_update_bodies_cannot_reference_another_school(string role)
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);
        var client = Actor(world, role);
        var before = await FingerprintAsync(b);
        var forbidden = HttpStatusCode.Forbidden;
        var badRequest = HttpStatusCode.BadRequest;
        var foreignAdmission = NextAdmissionNo();
        var foreignSchoolAdmission = NextAdmissionNo();
        var importAdmission = NextAdmissionNo();

        var calls = new (string What, bool AdminOnly, HttpStatusCode Status, Func<Task<HttpResponseMessage>> Call)[]
        {
            // Another school's class is rejected exactly like an unknown class.
            ("student with B's class", false, badRequest, () => client.PostAsJsonAsync("/api/students", StudentTestSupport.TestStudentBody(foreignAdmission, b.ClassId))),
            ("move own student to B's class", false, badRequest, () => client.PutAsJsonAsync($"/api/students/{a.StudentId}", StudentTestSupport.TestStudentBody(a.StudentAdmissionNo, b.ClassId, $"Iso A Student moved"))),
            ("fee structure for B's class", true, badRequest, () => client.PostAsJsonAsync("/api/fee-structures", new { classId = b.ClassId, className = "x", monthlyTuitionFee = 5 })),
            ("own fee structure moved to B's class", true, badRequest, () => client.PutAsJsonAsync($"/api/fee-structures/{a.FeeStructureId}", new { classId = b.ClassId, className = "x", monthlyTuitionFee = 5 })),
            ("charge rule for B's class", true, badRequest, () => client.PostAsJsonAsync("/api/charge-rules", RuleBody(b.ClassId, b.ClassName))),
            ("own charge rule moved to B's class", true, badRequest, () => client.PutAsJsonAsync($"/api/charge-rules/{a.ChargeRuleId}", RuleBody(b.ClassId, b.ClassName))),
            // An explicit schoolId of another school is refused outright.
            ("student in school B", false, forbidden, () => client.PostAsJsonAsync("/api/students", StudentTestSupport.TestStudentBody(foreignSchoolAdmission, b.ClassId, schoolId: b.SchoolId))),
            ("class in school B", true, forbidden, () => client.PostAsJsonAsync("/api/students/classes", new { name = "Hijack Class", sortOrder = 3, schoolId = b.SchoolId })),
            ("fee structure in school B", true, forbidden, () => client.PostAsJsonAsync("/api/fee-structures", new { classId = b.ClassId, className = "x", monthlyTuitionFee = 5, schoolId = b.SchoolId })),
            ("transport fee in school B", true, forbidden, () => client.PostAsJsonAsync("/api/transport-fees", new { area = "Hijack Route", monthlyFee = 5, schoolId = b.SchoolId })),
            ("charge rule in school B", true, forbidden, () => client.PostAsJsonAsync("/api/charge-rules", RuleBody(null, "All", b.SchoolId))),
            ("own charge rule moved to school B", true, forbidden, () => client.PutAsJsonAsync($"/api/charge-rules/{a.ChargeRuleId}", RuleBody(null, "All", b.SchoolId))),
            ("bulk tuition for school B", true, forbidden, () => client.PostAsJsonAsync("/api/students/bulk-monthly-tuition", new { academicYear = "2026-27", monthIndex = 2, schoolId = b.SchoolId })),
            ("user in school B", true, forbidden, () => client.PostAsJsonAsync("/api/users", new { username = $"hijack.{Guid.NewGuid():N}"[..20], role = "Staff", schoolId = b.SchoolId, password = DefaultPassword })),
            ("own Staff moved to school B", true, forbidden, () => client.PutAsJsonAsync($"/api/users/{a.Staff.Id}", new { role = "Staff", schoolId = b.SchoolId, remarks = (string?)null })),
            ("import into school B", false, forbidden, () => ImportAsync(client, b.SchoolId, b.ClassName, importAdmission)),
            ("students of school B", false, forbidden, () => client.GetAsync($"/api/students?schoolId={b.SchoolId}")),
            // Charge types are global: only a SuperAdmin may add one.
            ("create charge type", false, forbidden, () => client.PostAsJsonAsync("/api/charge-types", new { name = $"Hijack {Guid.NewGuid():N}"[..20], isRecurringMonthly = false })),
        };

        foreach (var (what, adminOnly, status, call) in calls)
        {
            AssertStatus(await call(), Expected(role, adminOnly, status), what);
        }

        // Bulk tuition with B's class id touches no student at all (B's class matches nothing in A's scope).
        if (role == "Admin")
        {
            var bulk = await client.PostAsJsonAsync("/api/students/bulk-monthly-tuition", new { classId = b.ClassId, academicYear = "2026-27", monthIndex = 2 });
            await AssertStatusAsync(bulk, HttpStatusCode.OK);
            var result = await ReadJsonAsync(bulk);
            Assert.Equal(0, result.GetProperty("createdCount").GetInt32() + result.GetProperty("skippedNoFeeStructure").GetInt32() + result.GetProperty("skippedAlreadyExists").GetInt32());
        }

        Assert.Equal(before, await FingerprintAsync(b));
        await _factory.WithDbAsync(async db =>
        {
            var numbers = new[] { foreignAdmission, foreignSchoolAdmission, importAdmission };
            Assert.False(await db.Students.AnyAsync(s => numbers.Contains(s.AdmissionNo)), "a student was created");
            Assert.False(await db.FeeStructures.AnyAsync(f => f.ClassId == b.ClassId && f.SchoolId != b.SchoolId), "a fee structure points at B's class");
            Assert.False(await db.ChargeRules.AnyAsync(r => r.ClassId == b.ClassId && r.SchoolId != b.SchoolId), "a charge rule points at B's class");
            Assert.Equal(a.ClassId, await db.Students.Where(s => s.Id == a.StudentId).Select(s => s.ClassId).SingleAsync());
            Assert.Equal(a.SchoolId, await db.AppUsers.Where(u => u.Id == a.Staff.Id).Select(u => u.SchoolId).SingleAsync());
            Assert.Equal(a.SchoolId, await db.ChargeRules.Where(r => r.Id == a.ChargeRuleId).Select(r => r.SchoolId).SingleAsync());
            Assert.Equal(a.ClassId, await db.FeeStructures.Where(f => f.Id == a.FeeStructureId).Select(f => f.ClassId).SingleAsync());
        });
    }

    private static Task<HttpResponseMessage> ImportAsync(HttpClient client, string schoolId, string className, int admissionNo)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(XlsxBuilder.Build(
            new[] { "Admission No", "Student Name", "Class", "Father's Name", "Mother's Name" },
            new[] { new[] { admissionNo.ToString(), $"Hijack Import {admissionNo}", className, "Father", "Mother" } }));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "students.xlsx");
        return client.PostAsync($"/api/students/import?schoolId={schoolId}", content);
    }

    [Fact]
    public async Task Own_school_id_in_parameters_is_accepted()
    {
        var world = await WorldAsync();
        var a = world.A;

        // Blank or own school id behave the same for a school user.
        Assert.Equal(Ids(await OkJsonAsync(world.StaffA, "/api/students")), Ids(await OkJsonAsync(world.StaffA, $"/api/students?schoolId={a.SchoolId}")));

        var created = await world.AdminA.PostAsJsonAsync("/api/transport-fees", new { area = $"Own Route {Guid.NewGuid():N}"[..20], monthlyFee = 10, schoolId = a.SchoolId });
        await AssertStatusAsync(created, HttpStatusCode.Created);
        Assert.Equal(a.SchoolId, (await ReadJsonAsync(created)).GetProperty("schoolId").GetString());
    }

    // ---------------------------------------------------------------- SuperAdmin

    [Fact]
    public async Task SuperAdmin_sees_both_schools_and_can_filter_by_school()
    {
        var world = await WorldAsync();
        var (a, b) = (world.A, world.B);
        var sa = _factory.SuperAdmin;

        var schools = Ids(await OkJsonAsync(sa, "/api/schools"));
        Assert.Contains(a.SchoolId, schools);
        Assert.Contains(b.SchoolId, schools);
        Assert.Equal(b.SchoolId, (await OkJsonAsync(sa, $"/api/schools/{b.SchoolId}")).GetProperty("id").GetString());

        var allStudents = Ids(await OkJsonAsync(sa, "/api/students"));
        Assert.Contains(a.StudentId, allStudents);
        Assert.Contains(b.StudentId, allStudents);
        Assert.Equal(new[] { b.StudentId }, Ids(await OkJsonAsync(sa, $"/api/students?schoolId={b.SchoolId}")));

        await OkJsonAsync(sa, $"/api/students/{b.StudentId}/ledger");
        await OkJsonAsync(sa, $"/api/payments/{b.PaymentId}");

        var concessions = Ids(await OkJsonAsync(sa, "/api/dashboards/concessions"));
        Assert.Contains(a.PaymentId, concessions);
        Assert.Contains(b.PaymentId, concessions);
        var bConcessions = Ids(await OkJsonAsync(sa, $"/api/dashboards/concessions?schoolId={b.SchoolId}"));
        Assert.Equal(new[] { b.PaymentId }, bConcessions);
        var bDefaulters = await OkJsonAsync(sa, $"/api/dashboards/defaulters?schoolId={b.SchoolId}");
        Assert.All(bDefaulters.EnumerateArray(), d => Assert.Equal(b.StudentId, d.GetProperty("studentId").GetString()));
        Assert.Equal(1, (await OkJsonAsync(sa, $"/api/dashboards/executive?schoolId={b.SchoolId}")).GetProperty("studentCount").GetInt32());

        var bAudit = await OkJsonAsync(sa, $"/api/audit-log?schoolId={b.SchoolId}&pageSize=200");
        AssertOnlySchool(bAudit.GetProperty("items"), b.SchoolId, "SuperAdmin audit log filtered to B");
        Assert.Contains(bAudit.GetProperty("items").EnumerateArray(), i => i.GetProperty("recordId").GetString() == b.StudentId);

        var users = (await OkJsonAsync(sa, "/api/users")).EnumerateArray().Select(u => u.GetProperty("username").GetString()).ToList();
        Assert.Contains(a.Admin.Username, users);
        Assert.Contains(b.Admin.Username, users);

        foreach (var url in new[] { "/api/fee-structures", "/api/transport-fees", "/api/charge-rules", "/api/students/classes" })
        {
            var list = Ids(await OkJsonAsync(sa, url));
            Assert.Contains(list, id => id == a.FeeStructureId || id == a.TransportFeeId || id == a.ChargeRuleId || id == a.ClassId);
            Assert.Contains(list, id => id == b.FeeStructureId || id == b.TransportFeeId || id == b.ChargeRuleId || id == b.ClassId);
        }
    }

    [Fact]
    public async Task Admin_can_still_manage_own_school()
    {
        var world = await WorldAsync();
        var a = world.A;

        var school = await OkJsonAsync(world.AdminA, $"/api/schools/{a.SchoolId}");
        var update = await world.AdminA.PutAsJsonAsync($"/api/schools/{a.SchoolId}", new
        {
            name = school.GetProperty("name").GetString(),
            academicYearStartMonth = school.GetProperty("academicYearStartMonth").GetInt32(),
            currentAcademicYear = school.GetProperty("currentAcademicYear").GetString(),
            status = school.GetProperty("status").GetString(),
        });
        await AssertStatusAsync(update, HttpStatusCode.OK);
        // Staff may read their school but not edit it.
        AssertStatus(await world.StaffA.PutAsJsonAsync($"/api/schools/{a.SchoolId}", AuthorizationTests.SchoolBody("Staff Edit")), HttpStatusCode.Forbidden, "Staff edits own school");

        // ...and may not change its status (SuperAdmin-only); the update is refused as a whole and nothing changes.
        var suspend = await world.AdminA.PutAsJsonAsync($"/api/schools/{a.SchoolId}", new
        {
            name = "Renamed While Suspending",
            academicYearStartMonth = school.GetProperty("academicYearStartMonth").GetInt32(),
            currentAcademicYear = school.GetProperty("currentAcademicYear").GetString(),
            status = "Suspended",
        });
        AssertStatus(suspend, HttpStatusCode.Forbidden, "Admin changes own school's status");
        Assert.Contains("Only a SuperAdmin can change a school's status", await suspend.Content.ReadAsStringAsync());
        var stored = await _factory.WithDbAsync(db => db.Schools.Where(s => s.Id == a.SchoolId).Select(s => new { s.Name, s.Status }).SingleAsync());
        Assert.Equal((school.GetProperty("name").GetString(), school.GetProperty("status").GetString()), (stored.Name, stored.Status));

        // A SuperAdmin may change it (and back).
        var originalStatus = school.GetProperty("status").GetString()!;
        foreach (var status in new[] { "Suspended", originalStatus })
        {
            await AssertStatusAsync(await _factory.SuperAdmin.PutAsJsonAsync($"/api/schools/{a.SchoolId}", new
            {
                name = school.GetProperty("name").GetString(),
                academicYearStartMonth = school.GetProperty("academicYearStartMonth").GetInt32(),
                currentAcademicYear = school.GetProperty("currentAcademicYear").GetString(),
                status,
            }), HttpStatusCode.OK);
        }

        await AssertStatusAsync(await world.AdminA.PutAsJsonAsync($"/api/transport-fees/{a.TransportFeeId}", new { area = a.TransportArea, monthlyFee = 300 }), HttpStatusCode.OK);
        await AssertStatusAsync(await world.AdminA.PutAsJsonAsync($"/api/users/{a.Staff.Id}", new { role = "Staff", schoolId = a.SchoolId, remarks = "Own staff note" }), HttpStatusCode.OK);
    }
}
