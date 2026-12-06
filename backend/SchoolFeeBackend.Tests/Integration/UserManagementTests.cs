using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class UserManagementTests
{
    private readonly ApiFactory _factory;

    public UserManagementTests(ApiFactory factory) => _factory = factory;

    private static readonly UserActor OtherSuperAdmin = new("someone-else", "someone-else", "SuperAdmin", null);

    private Task<string> UserIdAsync(string username)
        => _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Username == username).Select(u => u.Id).SingleAsync());

    private static async Task AssertGeneralErrorAsync(HttpResponseMessage response, string expectedFragment)
    {
        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        var message = (await ReadJsonAsync(response)).GetProperty("errors").GetProperty("general")[0].GetString();
        Assert.Contains(expectedFragment, message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Audit_entries_record_the_acting_user_on_create_deactivate_and_delete()
    {
        var user = await CreateUserAsync(_factory.Admin);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = false }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = true }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/users/{user.Id}"), HttpStatusCode.NoContent);

        var entries = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(a => a.TableName == "AppUser" && a.RecordId == user.Id)
            .Select(a => new { a.Field, a.NewValue, a.ChangedBy })
            .ToListAsync());

        Assert.Equal(4, entries.Count);
        Assert.All(entries, e => Assert.Equal(ApiFactory.AdminUser, e.ChangedBy));
        Assert.Contains(entries, e => e.Field == "Created");
        Assert.Contains(entries, e => e.Field == "Active" && e.NewValue == "False");
        Assert.Contains(entries, e => e.Field == "Active" && e.NewValue == "True");
        Assert.Contains(entries, e => e.Field == "Deleted");
    }

    [Fact]
    public async Task SuperAdmin_actions_are_attributed_to_the_SuperAdmin_username()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, schoolId: ApiFactory.SeedSchoolId);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = false }), HttpStatusCode.NoContent);

        var actors = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(a => a.TableName == "AppUser" && a.RecordId == user.Id)
            .Select(a => a.ChangedBy)
            .ToListAsync());
        Assert.Equal(2, actors.Count);
        Assert.All(actors, actor => Assert.Equal(ApiFactory.SuperAdminUser, actor));
    }

    [Fact]
    public async Task Admin_cannot_deactivate_or_delete_themselves()
    {
        var admin = await CreateUserAsync(_factory.SuperAdmin, role: "Admin", schoolId: ApiFactory.SeedSchoolId);
        using var client = await _factory.LoginClientAsync(admin.Username, admin.Password);

        await AssertGeneralErrorAsync(await client.PostAsJsonAsync($"/api/users/{admin.Id}/active", new { active = false }), "own account");
        await AssertGeneralErrorAsync(await client.DeleteAsync($"/api/users/{admin.Id}"), "own account");

        // Still active and still signed in.
        await AssertStatusAsync(await client.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        Assert.True(await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Id == admin.Id).Select(u => u.Active).SingleAsync()));
    }

    [Fact]
    public async Task SuperAdmin_cannot_deactivate_or_delete_themselves()
    {
        var superAdminId = await UserIdAsync(ApiFactory.SuperAdminUser);

        await AssertGeneralErrorAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{superAdminId}/active", new { active = false }), "own account");
        await AssertGeneralErrorAsync(await _factory.SuperAdmin.DeleteAsync($"/api/users/{superAdminId}"), "own account");
        await AssertStatusAsync(await _factory.SuperAdmin.GetAsync("/api/auth/me"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_SuperAdmin_can_deactivate_and_delete_another_SuperAdmin()
    {
        var other = await CreateUserAsync(_factory.SuperAdmin, role: "SuperAdmin");
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{other.Id}/active", new { active = false }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.SuperAdmin.DeleteAsync($"/api/users/{other.Id}"), HttpStatusCode.NoContent);
    }

    /// <summary>
    /// Through the API the acting SuperAdmin is always another active SuperAdmin, so the last-SuperAdmin rule is exercised
    /// at the service level: inside a rolled-back transaction every other SuperAdmin is deactivated first.
    /// </summary>
    [Fact]
    public async Task The_last_active_SuperAdmin_cannot_be_deactivated_or_deleted()
    {
        var superAdminId = await UserIdAsync(ApiFactory.SuperAdminUser);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
        var service = scope.ServiceProvider.GetRequiredService<UserService>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.AppUsers.Where(u => u.Role == "SuperAdmin" && u.Id != superAdminId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Active, false));

        var deactivate = await Assert.ThrowsAsync<ValidationException>(() => service.SetActiveAsync(superAdminId, false, OtherSuperAdmin));
        Assert.Contains("last active SuperAdmin", deactivate.Message);

        var delete = await Assert.ThrowsAsync<ValidationException>(() => service.DeleteUserAsync(superAdminId, OtherSuperAdmin));
        Assert.Contains("last active SuperAdmin", delete.Message);

        await transaction.RollbackAsync();
        Assert.True(await _factory.WithDbAsync(d => d.AppUsers.Where(u => u.Id == superAdminId).Select(u => u.Active).SingleAsync()));
    }

    [Fact]
    public async Task Admin_cannot_deactivate_a_SuperAdmin()
    {
        var superAdminId = await UserIdAsync(ApiFactory.SuperAdminUser);
        // SuperAdmins belong to no school, so an Admin cannot even see them: 404, not 403.
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Admin.PostAsJsonAsync($"/api/users/{superAdminId}/active", new { active = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.Admin.DeleteAsync($"/api/users/{superAdminId}")).StatusCode);
    }
}
