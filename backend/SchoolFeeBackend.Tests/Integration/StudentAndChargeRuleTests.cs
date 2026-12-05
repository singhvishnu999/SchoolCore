using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class StudentTests
{
    private readonly ApiFactory _factory;

    public StudentTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Deleting_a_student_with_payments_returns_409_and_keeps_records()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 300, "2020-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.Admin, studentId, 100)).GetProperty("id").GetString();

        var response = await _factory.Admin.DeleteAsync($"/api/students/{studentId}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AssertStatusAsync(await _factory.Admin.GetAsync($"/api/students/{studentId}"), HttpStatusCode.OK);
        await AssertStatusAsync(await _factory.Admin.GetAsync($"/api/payments/{paymentId}"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Deleting_a_student_with_voided_payment_is_still_409()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 300, "2020-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.Admin, studentId, 100)).GetProperty("id").GetString();
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Voided for test", changedBy = "x" }), HttpStatusCode.NoContent);

        Assert.Equal(HttpStatusCode.Conflict, (await _factory.Admin.DeleteAsync($"/api/students/{studentId}")).StatusCode);
    }

    [Fact]
    public async Task Deleting_a_student_without_payments_removes_student_and_charges()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);

        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/students/{studentId}"), HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Admin.GetAsync($"/api/students/{studentId}")).StatusCode);
        var charges = await _factory.WithDbAsync(db => db.StudentCharges.CountAsync(c => c.StudentId == studentId));
        Assert.Equal(0, charges);
    }

    [Fact]
    public async Task Staff_cannot_delete_students()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.Staff.DeleteAsync($"/api/students/{studentId}")).StatusCode);
    }

    [Fact]
    public async Task Class_lookup_is_school_scoped()
    {
        var otherSchoolId = await AuthorizationTests.CreateSchoolAsync(_factory);
        var foreignClassId = await AuthorizationTests.CreateClassAsync(_factory, otherSchoolId);

        // Admin's class list does not include another school's classes.
        var classes = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/students/classes"));
        Assert.DoesNotContain(classes.EnumerateArray(), c => c.GetProperty("id").GetString() == foreignClassId);
        Assert.All(classes.EnumerateArray(), c => Assert.Equal(ApiFactory.SeedSchoolId, c.GetProperty("schoolId").GetString()));

        // Creating a student in the Admin's school with another school's class id is rejected.
        var admissionNo = NextAdmissionNo();
        var response = await _factory.Admin.PostAsJsonAsync("/api/students", StudentBody(admissionNo, foreignClassId, "Other Class"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("does not exist for this school", await response.Content.ReadAsStringAsync());
        var created = await _factory.WithDbAsync(db => db.Students.AnyAsync(s => s.AdmissionNo == admissionNo));
        Assert.False(created);

        // Moving an existing student into a foreign class is rejected too.
        var studentId = await CreateStudentAsync(_factory.Admin);
        var updateAdmissionNo = await _factory.WithDbAsync(db => db.Students.Where(s => s.Id == studentId).Select(s => s.AdmissionNo).SingleAsync());
        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", StudentBody(updateAdmissionNo, foreignClassId, "Other Class"));
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        var classId = await _factory.WithDbAsync(db => db.Students.Where(s => s.Id == studentId).Select(s => s.ClassId).SingleAsync());
        Assert.Equal("cls-nur", classId);
    }

    [Fact]
    public async Task Class_name_comes_from_the_class_not_the_client()
    {
        var response = await _factory.Admin.PostAsJsonAsync("/api/students", StudentBody(NextAdmissionNo(), "cls-1", "Totally Wrong Name"));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        Assert.Equal("Class 1", (await ReadJsonAsync(response)).GetProperty("className").GetString());
    }

    [Fact]
    public async Task Duplicate_admission_number_is_rejected()
    {
        var admissionNo = NextAdmissionNo();
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync("/api/students", StudentBody(admissionNo, "cls-nur", "Nursery")), HttpStatusCode.Created);

        var duplicate = await _factory.Admin.PostAsJsonAsync("/api/students", StudentBody(admissionNo, "cls-lkg", "LKG"));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Contains("already exists", await duplicate.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Student_search_uses_case_insensitive_name_match()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var name = await _factory.WithDbAsync(db => db.Students.Where(s => s.Id == studentId).Select(s => s.Name).SingleAsync());

        var response = await _factory.Staff.GetAsync($"/api/students?search={Uri.EscapeDataString(name.ToUpperInvariant())}");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var results = await ReadJsonAsync(response);
        Assert.Contains(results.EnumerateArray(), s => s.GetProperty("id").GetString() == studentId);
    }

    [Fact]
    public async Task Invalid_student_payload_returns_400()
    {
        var response = await _factory.Admin.PostAsJsonAsync("/api/students", new { admissionNo = 0, name = "X", classId = "cls-nur", className = "Nursery", status = "Active" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

[Collection(ApiCollection.Name)]
public class ChargeRuleTests
{
    private readonly ApiFactory _factory;

    public ChargeRuleTests(ApiFactory factory) => _factory = factory;

    private async Task<string> CurrentAcademicYearAsync()
    {
        var schools = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/schools"));
        return schools.EnumerateArray().Single().GetProperty("currentAcademicYear").GetString()!;
    }

    private static object RuleBody(string? classId, string className, int monthIndex, decimal amount, string academicYear) => new
    {
        classId,
        className,
        chargeTypeId = "ct-uniform",
        chargeTypeName = "Uniform",
        monthIndex,
        amount,
        mandatory = true,
        remarks = "Integration test rule",
        academicYear,
    };

    [Fact]
    public async Task Admin_can_create_an_all_classes_rule_and_new_students_get_it()
    {
        var academicYear = await CurrentAcademicYearAsync();
        const decimal amount = 123.45m;

        var response = await _factory.Admin.PostAsJsonAsync("/api/charge-rules", RuleBody(null, "All", 2, amount, academicYear));

        await AssertStatusAsync(response, HttpStatusCode.Created);
        var rule = await ReadJsonAsync(response);
        Assert.Equal(JsonValueKind.Null, rule.GetProperty("classId").ValueKind);
        Assert.Equal(ApiFactory.SeedSchoolId, rule.GetProperty("schoolId").GetString());
        Assert.Equal(2, rule.GetProperty("monthIndex").GetInt32());

        var rules = await ReadJsonAsync(await _factory.Staff.GetAsync("/api/charge-rules"));
        Assert.Contains(rules.EnumerateArray(), r => r.GetProperty("id").GetString() == rule.GetProperty("id").GetString());

        // A student in any class created afterwards gets the rule's charge.
        var studentId = await CreateStudentAsync(_factory.Admin, "cls-2", "Class 2");
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        Assert.Contains(ledger.Charges, c => c.Amount == amount);
    }

    [Fact]
    public async Task Admin_cannot_create_a_rule_for_another_school()
    {
        var academicYear = await CurrentAcademicYearAsync();
        var response = await _factory.Admin.PostAsJsonAsync("/api/charge-rules", new
        {
            schoolId = "some-other-school",
            classId = (string?)null,
            className = "All",
            chargeTypeId = "ct-uniform",
            chargeTypeName = "Uniform",
            monthIndex = 2,
            amount = 10,
            mandatory = false,
            academicYear,
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(13, 100)]
    [InlineData(0, 100)]
    [InlineData(5, 0)]
    [InlineData(5, -10)]
    public async Task Invalid_rule_values_return_400(int monthIndex, decimal amount)
    {
        var academicYear = await CurrentAcademicYearAsync();
        var response = await _factory.Admin.PostAsJsonAsync("/api/charge-rules", RuleBody(null, "All", monthIndex, amount, academicYear));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

[Collection(ApiCollection.Name)]
public class StartupTests
{
    private readonly ApiFactory _factory;

    public StartupTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task All_migrations_apply_to_a_fresh_database()
    {
        var (pending, applied) = await _factory.WithDbAsync(async db =>
            ((await db.Database.GetPendingMigrationsAsync()).ToList(), (await db.Database.GetAppliedMigrationsAsync()).ToList()));

        Assert.Empty(pending);
        Assert.NotEmpty(applied);
    }

    [Fact]
    public async Task App_runs_against_the_throwaway_database()
    {
        var database = await _factory.WithDbAsync(db => Task.FromResult(db.Database.GetDbConnection().Database));
        Assert.Equal(_factory.DatabaseName, database);
        Assert.StartsWith("schoolfee_test_", database);
    }

    [Fact]
    public async Task Development_seed_creates_demo_school_and_accounts()
    {
        var (schools, users, students) = await _factory.WithDbAsync(async db =>
            (await db.Schools.CountAsync(s => s.Id == ApiFactory.SeedSchoolId),
             await db.AppUsers.Select(u => u.Username).ToListAsync(),
             await db.Students.CountAsync(s => s.SchoolId == ApiFactory.SeedSchoolId)));

        Assert.Equal(1, schools);
        Assert.Contains(ApiFactory.SuperAdminUser, users);
        Assert.Contains(ApiFactory.AdminUser, users);
        Assert.Contains(ApiFactory.StaffUser, users);
        Assert.True(students >= 60);
    }

    [Fact]
    public async Task Health_endpoint_is_public()
    {
        using var client = _factory.CreateAnonymousClient();
        var response = await client.GetAsync("/api/health");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.Equal("ok", (await ReadJsonAsync(response)).GetProperty("status").GetString());
    }
}
