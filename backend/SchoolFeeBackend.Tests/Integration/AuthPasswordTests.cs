using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuthPasswordTests
{
    private const string NewPassword = "Changed#Pass2";
    private readonly ApiFactory _factory;

    public AuthPasswordTests(ApiFactory factory) => _factory = factory;

    private static Task<HttpResponseMessage> ChangePasswordAsync(HttpClient client, string currentPassword, string newPassword)
        => client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword, newPassword });

    private static async Task<JsonElement> ReadErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("errors");
    }

    private Task<List<AuditLogEntry>> PasswordAuditAsync(string userId) => _factory.WithDbAsync(db => db.AuditLogEntries
        .Where(a => a.TableName == "AppUser" && a.RecordId == userId && a.Field == "Password")
        .ToListAsync());

    [Fact]
    public async Task Change_password_with_wrong_current_password_returns_400()
    {
        var user = await CreateUserAsync(_factory.Admin);
        using var client = await _factory.LoginClientAsync(user.Username, user.Password);

        var errors = await ReadErrorsAsync(await ChangePasswordAsync(client, "Wrong#Pass1", NewPassword));

        Assert.True(errors.TryGetProperty("currentPassword", out _), errors.ToString());
        // Nothing changed: the old password still works.
        await _factory.LoginClientAsync(user.Username, user.Password);
    }

    [Theory]
    [InlineData("short1A")]
    [InlineData("alllowercase1")]
    [InlineData("ALLUPPERCASE1")]
    [InlineData("NoDigitsHere")]
    public async Task Change_password_to_a_weak_password_returns_400(string weak)
    {
        var user = await CreateUserAsync(_factory.Admin);
        using var client = await _factory.LoginClientAsync(user.Username, user.Password);

        var errors = await ReadErrorsAsync(await ChangePasswordAsync(client, user.Password, weak));

        Assert.True(errors.TryGetProperty("newPassword", out _), errors.ToString());
    }

    [Fact]
    public async Task Change_password_requires_authentication()
    {
        using var anonymous = _factory.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await ChangePasswordAsync(anonymous, "x", NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Change_password_keeps_this_session_and_logs_out_other_sessions()
    {
        var user = await CreateUserAsync(_factory.Admin);
        using var current = await _factory.LoginClientAsync(user.Username, user.Password);
        var otherToken = await LoginTokenAsync(_factory, user.Username, user.Password);
        using var other = BearerClient(_factory, otherToken);
        await AssertStatusAsync(await other.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        var response = await ChangePasswordAsync(current, user.Password, NewPassword);

        await AssertStatusAsync(response, HttpStatusCode.NoContent);
        Assert.NotNull(ReadAuthCookie(response));
        await AssertStatusAsync(await current.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/auth/me")).StatusCode);

        using var anonymous = _factory.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/auth/login", new { username = user.Username, password = user.Password })).StatusCode);
        await _factory.LoginClientAsync(user.Username, NewPassword);

        var audit = Assert.Single(await PasswordAuditAsync(user.Id));
        Assert.Equal(user.Username, audit.ChangedBy);
        Assert.Null(audit.OldValue);
        Assert.Null(audit.NewValue);
    }

    [Fact]
    public async Task SuperAdmin_resets_any_password_and_the_users_sessions_end()
    {
        var user = await CreateUserAsync(_factory.Admin);
        var oldToken = await LoginTokenAsync(_factory, user.Username, user.Password);
        using var oldSession = BearerClient(_factory, oldToken);

        var response = await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{user.Id}/reset-password", new { newPassword = NewPassword });

        await AssertStatusAsync(response, HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/auth/me")).StatusCode);
        await _factory.LoginClientAsync(user.Username, NewPassword);

        var audit = Assert.Single(await PasswordAuditAsync(user.Id));
        Assert.Equal(ApiFactory.SuperAdminUser, audit.ChangedBy);
        Assert.Null(audit.OldValue);
        Assert.Null(audit.NewValue);
    }

    [Fact]
    public async Task SuperAdmin_can_reset_another_SuperAdmin()
    {
        var other = await CreateUserAsync(_factory.SuperAdmin, role: "SuperAdmin");
        await AssertStatusAsync(
            await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{other.Id}/reset-password", new { newPassword = NewPassword }),
            HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Admin_resets_password_of_own_school_user()
    {
        var user = await CreateUserAsync(_factory.Admin);
        await AssertStatusAsync(
            await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/reset-password", new { newPassword = NewPassword }),
            HttpStatusCode.NoContent);
        await _factory.LoginClientAsync(user.Username, NewPassword);
        Assert.Equal(ApiFactory.AdminUser, Assert.Single(await PasswordAuditAsync(user.Id)).ChangedBy);
    }

    [Fact]
    public async Task Admin_cannot_reset_a_SuperAdmin_password()
    {
        var superAdminId = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Username == ApiFactory.SuperAdminUser).Select(u => u.Id).SingleAsync());
        var response = await _factory.Admin.PostAsJsonAsync($"/api/users/{superAdminId}/reset-password", new { newPassword = NewPassword });
        // Not visible to an Admin at all (SuperAdmins belong to no school): reported as not found.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_reset_password_of_another_schools_user()
    {
        var schoolId = $"sch-{Guid.NewGuid():N}"[..20];
        var userId = Guid.NewGuid().ToString();
        await _factory.WithDbAsync(async db =>
        {
            db.Schools.Add(new School { Id = schoolId, Name = "Other School", CurrentAcademicYear = "2026-27", ReceiptPrefix = UniqueReceiptPrefix() });
            db.AppUsers.Add(new AppUser { Id = userId, Username = $"other.{Guid.NewGuid():N}"[..20], Role = "Staff", SchoolId = schoolId, Password = "x" });
            await db.SaveChangesAsync();
        });

        var response = await _factory.Admin.PostAsJsonAsync($"/api/users/{userId}/reset-password", new { newPassword = NewPassword });
        // Another school's user is not even confirmed to exist.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Staff_cannot_reset_passwords()
    {
        var user = await CreateUserAsync(_factory.Admin);
        var response = await _factory.Staff.PostAsJsonAsync($"/api/users/{user.Id}/reset-password", new { newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Reset_password_of_unknown_user_returns_404()
    {
        var response = await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{Guid.NewGuid()}/reset-password", new { newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Reset_to_a_weak_password_returns_400()
    {
        var user = await CreateUserAsync(_factory.Admin);
        var errors = await ReadErrorsAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/reset-password", new { newPassword = "weakpass" }));
        Assert.True(errors.TryGetProperty("newPassword", out _), errors.ToString());
        await _factory.LoginClientAsync(user.Username, user.Password);
    }
}
