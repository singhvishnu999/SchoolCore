using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuthorizationTests
{
    private readonly ApiFactory _factory;

    public AuthorizationTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Staff_cannot_read_audit_log()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.Staff.GetAsync("/api/audit-log")).StatusCode);
        await AssertStatusAsync(await _factory.Admin.GetAsync("/api/audit-log"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Staff_cannot_list_users()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.Staff.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Admin_lists_only_users_of_own_school()
    {
        var response = await _factory.Admin.GetAsync("/api/users");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var users = (await ReadJsonAsync(response)).EnumerateArray().ToList();

        Assert.NotEmpty(users);
        Assert.All(users, u => Assert.Equal(ApiFactory.SeedSchoolId, u.GetProperty("schoolId").GetString()));
        Assert.DoesNotContain(users, u => u.GetProperty("username").GetString() == ApiFactory.SuperAdminUser);
        // Password hashes are never exposed.
        Assert.All(users, u => Assert.False(u.TryGetProperty("password", out _)));
    }

    [Fact]
    public async Task Staff_cannot_void_a_payment()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var payment = await CreatePaymentAsync(_factory.Staff, studentId, 100);
        var paymentId = payment.GetProperty("id").GetString();

        var response = await _factory.Staff.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Staff should not void", changedBy = "x" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var status = await _factory.WithDbAsync(db => db.Payments.Where(p => p.Id == paymentId).Select(p => p.Status).SingleAsync());
        Assert.Equal("Active", status);
    }

    [Fact]
    public async Task Staff_cannot_create_charge_rules()
    {
        var response = await _factory.Staff.PostAsJsonAsync("/api/charge-rules", new
        {
            classId = (string?)null,
            className = "All",
            chargeTypeId = "ct-exam",
            chargeTypeName = "Exam Fee",
            monthIndex = 3,
            amount = 100,
            mandatory = true,
            academicYear = "2026-27",
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("SuperAdmin")]
    [InlineData(" SuperAdmin")]
    [InlineData("SuperAdmin ")]
    public async Task Admin_cannot_create_a_SuperAdmin(string role)
    {
        var username = $"escalate.{Guid.NewGuid():N}"[..24];
        var response = await _factory.Admin.PostAsJsonAsync("/api/users", new { username, role, password = "Escalate#Pass1" });

        // Rejected either by role validation (400) or the SuperAdmin guard (403) — never created.
        Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest, $"unexpected {(int)response.StatusCode}");
        var exists = await _factory.WithDbAsync(db => db.AppUsers.AnyAsync(u => u.Username == username));
        Assert.False(exists);
    }

    [Fact]
    public async Task Admin_creates_staff_only_in_own_school()
    {
        // Another school is refused outright (no silent rewrite); no school id means the Admin's own school.
        var otherSchool = $"staff.{Guid.NewGuid():N}"[..20];
        var refused = await _factory.Admin.PostAsJsonAsync("/api/users", new { username = otherSchool, role = "Staff", schoolId = "some-other-school", password = "Staff#Pass12" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(await _factory.WithDbAsync(db => db.AppUsers.AnyAsync(u => u.Username == otherSchool)));

        var username = $"staff.{Guid.NewGuid():N}"[..20];
        var response = await _factory.Admin.PostAsJsonAsync("/api/users", new { username, role = "Staff", password = "Staff#Pass12" });

        await AssertStatusAsync(response, HttpStatusCode.Created);
        var user = await ReadJsonAsync(response);
        Assert.Equal(ApiFactory.SeedSchoolId, user.GetProperty("schoolId").GetString());
        Assert.Equal("Staff", user.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Staff_cannot_create_users()
    {
        var response = await _factory.Staff.PostAsJsonAsync("/api/users", new { username = "staff.made.user", role = "Staff", password = "Staff#Pass12" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_and_staff_only_see_their_own_school()
    {
        await CreateSchoolAsync(_factory);

        var all = await ReadJsonAsync(await _factory.SuperAdmin.GetAsync("/api/schools"));
        Assert.True(all.GetArrayLength() >= 2);

        foreach (var client in new[] { _factory.Admin, _factory.Staff })
        {
            var response = await client.GetAsync("/api/schools");
            await AssertStatusAsync(response, HttpStatusCode.OK);
            var schools = await ReadJsonAsync(response);
            var school = Assert.Single(schools.EnumerateArray());
            Assert.Equal(ApiFactory.SeedSchoolId, school.GetProperty("id").GetString());
        }
    }

    [Fact]
    public async Task Admin_cannot_create_schools()
    {
        var response = await _factory.Admin.PostAsJsonAsync("/api/schools", SchoolBody("Admin Made School"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_read_another_schools_student()
    {
        var otherSchoolId = await CreateSchoolAsync(_factory);
        var classId = await CreateClassAsync(_factory, otherSchoolId);
        var response = await _factory.SuperAdmin.PostAsJsonAsync("/api/students", new
        {
            admissionNo = NextAdmissionNo(),
            name = "Other School Student",
            classId,
            className = "Other Class",
            transportOpted = false,
            birthCertificateSubmitted = false,
            aadhaarSubmitted = false,
            status = "Active",
            schoolId = otherSchoolId,
        });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        var studentId = (await ReadJsonAsync(response)).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Admin.GetAsync($"/api/students/{studentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Staff.GetAsync($"/api/students/{studentId}/fee-status")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostPaymentAsync(_factory.Admin, studentId!, 100)).StatusCode);

        var list = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/students"));
        Assert.DoesNotContain(list.EnumerateArray(), s => s.GetProperty("id").GetString() == studentId);
    }

    internal static object SchoolBody(string name) => new
    {
        name,
        academicYearStartMonth = 4,
        currentAcademicYear = "2026-27",
        status = "Active",
    };

    internal static async Task<string> CreateSchoolAsync(ApiFactory factory)
    {
        var response = await factory.SuperAdmin.PostAsJsonAsync("/api/schools", SchoolBody($"Other School {Guid.NewGuid():N}"[..20]));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    internal static async Task<string> CreateClassAsync(ApiFactory factory, string schoolId)
    {
        var response = await factory.SuperAdmin.PostAsJsonAsync("/api/students/classes", new { name = "Other Class", sortOrder = 1, schoolId });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }
}
