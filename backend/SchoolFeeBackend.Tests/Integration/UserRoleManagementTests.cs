using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// PUT /api/users/{id} (role / school / remarks) and the user-management permission hierarchy (UserPermissions) across
/// every user endpoint. Seeded actors: SuperAdmin vishnu.admin, Admin admin.rps and Staff staff.meena (school sch-rohtas).
/// </summary>
[Collection(ApiCollection.Name)]
public class UserRoleManagementTests
{
    private const string Seed = ApiFactory.SeedSchoolId;
    private const string NewPassword = "Changed#Pass2";
    private readonly ApiFactory _factory;

    public UserRoleManagementTests(ApiFactory factory) => _factory = factory;

    private static Task<HttpResponseMessage> PutUserAsync(HttpClient client, string id, string role, string? schoolId, string? remarks = null)
        => client.PutAsJsonAsync($"/api/users/{id}", new { role, schoolId, remarks });

    private async Task<(string Role, string? SchoolId, string? Remarks)> DbUserAsync(string id)
    {
        var user = await _factory.WithDbAsync(db => db.AppUsers.AsNoTracking().SingleAsync(u => u.Id == id));
        return (user.Role, user.SchoolId, user.Remarks);
    }

    private Task<string> UserIdAsync(string username)
        => _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Username == username).Select(u => u.Id).SingleAsync());

    private async Task<JsonElement> AssertOkUserAsync(HttpResponseMessage response, string expectedRole, string? expectedSchoolId)
    {
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        Assert.Equal(expectedRole, body.GetProperty("role").GetString());
        Assert.Equal(expectedSchoolId, body.GetProperty("schoolId").GetString());
        var id = body.GetProperty("id").GetString()!;
        var stored = await DbUserAsync(id);
        Assert.Equal(expectedRole, stored.Role);
        Assert.Equal(expectedSchoolId, stored.SchoolId);
        return body;
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, string key, string expectedFragment)
    {
        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(key, out var messages), errors.ToString());
        Assert.Contains(expectedFragment, messages[0].GetString(), StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertForbidden(HttpResponseMessage response, string what)
        => Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{what}: expected 403 but got {(int)response.StatusCode}");

    /// <summary>A user the actor cannot see at all (another school's user, or a SuperAdmin for an Admin) is "not found".</summary>
    private static void AssertNotFound(HttpResponseMessage response, string what)
        => Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{what}: expected 404 but got {(int)response.StatusCode}");

    private static void AssertRefused(HttpResponseMessage response, bool visible, string what)
    {
        if (visible) AssertForbidden(response, what);
        else AssertNotFound(response, what);
    }

    // ---------------------------------------------------------------- SuperAdmin

    [Fact]
    public async Task SuperAdmin_promotes_Staff_to_Admin()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", Seed);
        var body = await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Admin", Seed, "Promoted"), "Admin", Seed);

        // Same shape as GET /api/users items.
        Assert.Equal(user.Username, body.GetProperty("username").GetString());
        Assert.True(body.GetProperty("active").GetBoolean());
        Assert.Equal("Promoted", body.GetProperty("remarks").GetString());
        Assert.True(body.TryGetProperty("lastLogin", out _));
    }

    [Fact]
    public async Task SuperAdmin_promotes_Admin_to_SuperAdmin_and_the_school_is_cleared()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, "Admin", Seed);
        // A school sent with the SuperAdmin role is ignored: SuperAdmins never belong to a school.
        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "SuperAdmin", Seed), "SuperAdmin", null);
    }

    [Fact]
    public async Task SuperAdmin_demotes_another_SuperAdmin_to_Staff_with_a_school()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, "SuperAdmin");
        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Staff", Seed), "Staff", Seed);
    }

    [Fact]
    public async Task SuperAdmin_moves_a_user_to_another_school()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", Seed);
        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Staff", $" {otherSchool} "), "Staff", otherSchool);
    }

    [Fact]
    public async Task Nobody_can_change_their_own_role_or_school()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        var superAdmin = await CreateUserAsync(_factory.SuperAdmin, "SuperAdmin");
        using var superAdminClient = await _factory.LoginClientAsync(superAdmin.Username, superAdmin.Password);

        await AssertErrorAsync(await PutUserAsync(superAdminClient, superAdmin.Id, "Admin", Seed), "general", "own role");
        await AssertErrorAsync(await PutUserAsync(superAdminClient, superAdmin.Id, "Staff", Seed), "general", "own role");
        Assert.Equal("SuperAdmin", (await DbUserAsync(superAdmin.Id)).Role);

        // Remarks-only edit of your own account is allowed (role/school unchanged; the session survives).
        await AssertOkUserAsync(await PutUserAsync(superAdminClient, superAdmin.Id, "SuperAdmin", null, "My note"), "SuperAdmin", null);
        await AssertStatusAsync(await superAdminClient.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        var admin = await CreateUserAsync(_factory.SuperAdmin, "Admin", Seed);
        using var adminClient = await _factory.LoginClientAsync(admin.Username, admin.Password);
        await AssertErrorAsync(await PutUserAsync(adminClient, admin.Id, "Staff", Seed), "general", "own role");
        await AssertErrorAsync(await PutUserAsync(adminClient, admin.Id, "Admin", otherSchool), "general", "own school");
        Assert.Equal(("Admin", (string?)Seed), ((await DbUserAsync(admin.Id)).Role, (await DbUserAsync(admin.Id)).SchoolId));
    }

    /// <summary>
    /// Through the API the acting SuperAdmin is always another active SuperAdmin (and cannot demote themselves), so the
    /// last-SuperAdmin rule is exercised at the service level inside a rolled-back transaction.
    /// </summary>
    [Fact]
    public async Task The_last_active_SuperAdmin_cannot_be_demoted()
    {
        var superAdminId = await UserIdAsync(ApiFactory.SuperAdminUser);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
        var service = scope.ServiceProvider.GetRequiredService<UserService>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.AppUsers.Where(u => u.Role == "SuperAdmin" && u.Id != superAdminId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Active, false));

        var actor = new UserActor("someone-else", "someone-else", "SuperAdmin", null);
        var demote = await Assert.ThrowsAsync<ValidationException>(() => service.UpdateUserAsync(superAdminId, new UserUpdateRequest("Admin", Seed, null), actor));
        Assert.Contains("last active SuperAdmin", demote.Message);

        await transaction.RollbackAsync();
        Assert.Equal("SuperAdmin", (await DbUserAsync(superAdminId)).Role);
    }

    // ---------------------------------------------------------------- Admin

    [Fact]
    public async Task Admin_edits_remarks_of_own_school_Staff_without_ending_their_sessions()
    {
        var staff = await CreateUserAsync(_factory.Admin);
        var token = await LoginTokenAsync(_factory, staff.Username, staff.Password);
        using var session = BearerClient(_factory, token);

        var body = await AssertOkUserAsync(await PutUserAsync(_factory.Admin, staff.Id, "Staff", Seed, "  Front desk  "), "Staff", Seed);
        Assert.Equal("Front desk", body.GetProperty("remarks").GetString());

        // A blank school id means the Admin's own school (the only one they can assign).
        body = await AssertOkUserAsync(await PutUserAsync(_factory.Admin, staff.Id, " Staff ", null, "Accounts"), "Staff", Seed);
        Assert.Equal("Accounts", body.GetProperty("remarks").GetString());

        await AssertStatusAsync(await session.GetAsync("/api/auth/me"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Admin_cannot_edit_Admins_SuperAdmins_or_other_schools_users()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        // Visible (own school) but not manageable: 403. Invisible (other school, SuperAdmin): 404, so they are not confirmed.
        var targets = new (string What, string Id, string Role, string? School, bool Visible)[]
        {
            ("own-school Admin", (await CreateUserAsync(_factory.SuperAdmin, "Admin", Seed)).Id, "Admin", Seed, true),
            ("other-school Staff", (await CreateUserAsync(_factory.SuperAdmin, "Staff", otherSchool)).Id, "Staff", otherSchool, false),
            ("other-school Admin", (await CreateUserAsync(_factory.SuperAdmin, "Admin", otherSchool)).Id, "Admin", otherSchool, false),
            ("SuperAdmin", await UserIdAsync(ApiFactory.SuperAdminUser), "SuperAdmin", null, false),
        };

        foreach (var target in targets)
        {
            AssertRefused(await PutUserAsync(_factory.Admin, target.Id, target.Role, target.School, "Hijacked"), target.Visible, target.What);
            AssertRefused(await PutUserAsync(_factory.Admin, target.Id, "Staff", Seed, "Hijacked"), target.Visible, target.What + " -> own Staff");
            var stored = await DbUserAsync(target.Id);
            Assert.Equal((target.Role, target.School), (stored.Role, stored.SchoolId));
            Assert.NotEqual("Hijacked", stored.Remarks);
        }
    }

    [Fact]
    public async Task Admin_cannot_promote_Staff_or_move_them_to_another_school()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        var staff = await CreateUserAsync(_factory.Admin);

        AssertForbidden(await PutUserAsync(_factory.Admin, staff.Id, "Admin", Seed), "promote to Admin");
        AssertForbidden(await PutUserAsync(_factory.Admin, staff.Id, "SuperAdmin", null), "promote to SuperAdmin");
        AssertForbidden(await PutUserAsync(_factory.Admin, staff.Id, "Staff", otherSchool), "move to another school");
        AssertForbidden(await PutUserAsync(_factory.Admin, staff.Id, "Staff", "no-such-school"), "move to an unknown school");

        var stored = await DbUserAsync(staff.Id);
        Assert.Equal(("Staff", (string?)Seed), (stored.Role, stored.SchoolId));
    }

    [Fact]
    public async Task Admin_creates_only_Staff_in_their_own_school()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);

        var staff = await CreateUserAsync(_factory.Admin, "Staff", Seed);
        Assert.Equal(("Staff", (string?)Seed), ((await DbUserAsync(staff.Id)).Role, (await DbUserAsync(staff.Id)).SchoolId));

        foreach (var (role, schoolId, what) in new[] { ("Admin", Seed, "Admin"), ("Admin", (string?)null, "Admin (no school)"), ("Staff", otherSchool, "Staff in another school") })
        {
            var username = $"deny.{Guid.NewGuid():N}"[..20];
            AssertForbidden(await _factory.Admin.PostAsJsonAsync("/api/users", new { username, role, schoolId, password = DefaultPassword }), what);
            Assert.False(await _factory.WithDbAsync(db => db.AppUsers.AnyAsync(u => u.Username == username)));
        }
    }

    [Fact]
    public async Task Admin_resets_activates_and_deletes_only_own_school_Staff()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        var ownAdmin = await CreateUserAsync(_factory.SuperAdmin, "Admin", Seed);
        var otherStaff = await CreateUserAsync(_factory.SuperAdmin, "Staff", otherSchool);

        foreach (var (target, what, visible) in new[] { (ownAdmin, "own-school Admin", true), (otherStaff, "other-school Staff", false) })
        {
            AssertRefused(await _factory.Admin.PostAsJsonAsync($"/api/users/{target.Id}/reset-password", new { newPassword = NewPassword }), visible, what + " reset");
            AssertRefused(await _factory.Admin.PostAsJsonAsync($"/api/users/{target.Id}/active", new { active = false }), visible, what + " deactivate");
            AssertRefused(await _factory.Admin.DeleteAsync($"/api/users/{target.Id}"), visible, what + " delete");
            await _factory.LoginClientAsync(target.Username, target.Password); // untouched: old password, still active
        }

        var ownStaff = await CreateUserAsync(_factory.Admin);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{ownStaff.Id}/reset-password", new { newPassword = NewPassword }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{ownStaff.Id}/active", new { active = false }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{ownStaff.Id}/active", new { active = true }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/users/{ownStaff.Id}"), HttpStatusCode.NoContent);
        Assert.False(await _factory.WithDbAsync(db => db.AppUsers.AnyAsync(u => u.Id == ownStaff.Id)));
    }

    // ---------------------------------------------------------------- Staff

    [Fact]
    public async Task Staff_cannot_manage_any_user()
    {
        var target = await CreateUserAsync(_factory.Admin);
        var staff = _factory.Staff;

        AssertForbidden(await PutUserAsync(staff, target.Id, "Staff", Seed, "x"), "edit");
        AssertForbidden(await staff.PostAsJsonAsync("/api/users", new { username = $"s.{Guid.NewGuid():N}"[..20], role = "Staff", password = DefaultPassword }), "create");
        AssertForbidden(await staff.PostAsJsonAsync($"/api/users/{target.Id}/reset-password", new { newPassword = NewPassword }), "reset");
        AssertForbidden(await staff.PostAsJsonAsync($"/api/users/{target.Id}/active", new { active = false }), "deactivate");
        AssertForbidden(await staff.DeleteAsync($"/api/users/{target.Id}"), "delete");
        AssertForbidden(await staff.GetAsync("/api/users"), "list");

        await _factory.LoginClientAsync(target.Username, target.Password);
    }

    // ---------------------------------------------------------------- Validation, sessions, audit

    [Fact]
    public async Task Invalid_role_or_school_returns_400_with_field_keys()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", Seed);

        await AssertErrorAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Manager", Seed), "role", "Role must be one of");
        await AssertErrorAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "admin", Seed), "role", "Role must be one of");
        await AssertErrorAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Admin", null), "schoolId", "school must be selected");
        await AssertErrorAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Staff", "   "), "schoolId", "school must be selected");
        await AssertErrorAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Staff", "no-such-school"), "schoolId", "does not exist");

        var stored = await DbUserAsync(user.Id);
        Assert.Equal(("Staff", (string?)Seed), (stored.Role, stored.SchoolId));
    }

    [Fact]
    public async Task Missing_role_is_rejected_and_unknown_user_returns_404()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", Seed);
        await AssertStatusAsync(await _factory.SuperAdmin.PutAsJsonAsync($"/api/users/{user.Id}", new { schoolId = Seed }), HttpStatusCode.BadRequest);
        await AssertStatusAsync(await PutUserAsync(_factory.SuperAdmin, Guid.NewGuid().ToString(), "Staff", Seed), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Role_or_school_change_ends_the_users_existing_sessions()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", Seed);

        using var beforeRoleChange = BearerClient(_factory, await LoginTokenAsync(_factory, user.Username, user.Password));
        await AssertStatusAsync(await beforeRoleChange.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Admin", Seed), "Admin", Seed);
        Assert.Equal(HttpStatusCode.Unauthorized, (await beforeRoleChange.GetAsync("/api/auth/me")).StatusCode);

        // A new login carries the new role.
        var token = await LoginTokenAsync(_factory, user.Username, user.Password);
        Assert.Contains(ReadJwt(token).Claims, c => c.Value == "Admin");

        using var beforeSchoolChange = BearerClient(_factory, token);
        await AssertStatusAsync(await beforeSchoolChange.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Admin", otherSchool), "Admin", otherSchool);
        Assert.Equal(HttpStatusCode.Unauthorized, (await beforeSchoolChange.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Changes_are_audited_with_the_acting_user_and_old_and_new_values()
    {
        var otherSchool = await StudentTestSupport.CreateSchoolAsync(_factory);
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", Seed);

        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Admin", otherSchool, "Moved"), "Admin", otherSchool);
        // An identical request changes nothing and writes no audit rows.
        await AssertOkUserAsync(await PutUserAsync(_factory.SuperAdmin, user.Id, "Admin", otherSchool, "Moved"), "Admin", otherSchool);

        var entries = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(a => a.TableName == "AppUser" && a.RecordId == user.Id && a.Field != "Created")
            .ToListAsync());

        Assert.Equal(3, entries.Count);
        Assert.All(entries, e => Assert.Equal(ApiFactory.SuperAdminUser, e.ChangedBy));
        Assert.Contains(entries, e => e.Field == "Role" && e.OldValue == "Staff" && e.NewValue == "Admin");
        Assert.Contains(entries, e => e.Field == "SchoolId" && e.OldValue == Seed && e.NewValue == otherSchool);
        Assert.Contains(entries, e => e.Field == "Remarks" && e.OldValue == null && e.NewValue == "Moved");

        // Admin remarks edits are attributed to the Admin.
        var staff = await CreateUserAsync(_factory.Admin);
        await AssertOkUserAsync(await PutUserAsync(_factory.Admin, staff.Id, "Staff", Seed, "Note"), "Staff", Seed);
        var remarks = await _factory.WithDbAsync(db => db.AuditLogEntries.SingleAsync(a => a.TableName == "AppUser" && a.RecordId == staff.Id && a.Field == "Remarks"));
        Assert.Equal(ApiFactory.AdminUser, remarks.ChangedBy);
    }
}
