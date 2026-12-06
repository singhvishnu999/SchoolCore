using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuditLogPagingTests
{
    private readonly ApiFactory _factory;

    public AuditLogPagingTests(ApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> GetPageAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/audit-log{query}");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    [Fact]
    public async Task Returns_a_paged_result_newest_first()
    {
        // Make sure there are at least three entries.
        for (var i = 0; i < 3; i++) await CreateUserAsync(_factory.Admin);

        var page = await GetPageAsync(_factory.Admin, "?page=1&pageSize=2");

        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(2, page.GetProperty("pageSize").GetInt32());
        Assert.True(page.GetProperty("total").GetInt32() >= 3);
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        var timestamps = items.Select(i => i.GetProperty("changedAt").GetString()!).ToList();
        Assert.True(string.CompareOrdinal(timestamps[0], timestamps[1]) >= 0, "entries must be newest first");
        foreach (var name in new[] { "id", "schoolId", "tableName", "recordId", "field", "oldValue", "newValue", "changedBy", "changedAt", "reason" })
        {
            Assert.True(items[0].TryGetProperty(name, out _), $"missing {name}");
        }

        // Page 2 continues where page 1 ended.
        var second = await GetPageAsync(_factory.Admin, "?page=2&pageSize=2");
        var secondIds = second.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList();
        Assert.DoesNotContain(items[0].GetProperty("id").GetString(), secondIds);
        Assert.DoesNotContain(items[1].GetProperty("id").GetString(), secondIds);
    }

    [Fact]
    public async Task Defaults_and_clamps_paging_parameters()
    {
        var defaults = await GetPageAsync(_factory.Admin, "");
        Assert.Equal(1, defaults.GetProperty("page").GetInt32());
        Assert.Equal(50, defaults.GetProperty("pageSize").GetInt32());

        var clamped = await GetPageAsync(_factory.Admin, "?page=0&pageSize=100000");
        Assert.Equal(1, clamped.GetProperty("page").GetInt32());
        Assert.Equal(200, clamped.GetProperty("pageSize").GetInt32());

        var beyond = await GetPageAsync(_factory.Admin, "?page=100000&pageSize=10");
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        Assert.True(beyond.GetProperty("total").GetInt32() > 0);
    }

    [Fact]
    public async Task Filters_by_table_and_record_id()
    {
        var user = await CreateUserAsync(_factory.Admin);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = false }), HttpStatusCode.NoContent);

        var page = await GetPageAsync(_factory.Admin, $"?table=AppUser&recordId={user.Id}");

        Assert.Equal(2, page.GetProperty("total").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.All(items, i =>
        {
            Assert.Equal("AppUser", i.GetProperty("tableName").GetString());
            Assert.Equal(user.Id, i.GetProperty("recordId").GetString());
            Assert.Equal(ApiFactory.AdminUser, i.GetProperty("changedBy").GetString());
        });
        // Newest first: the deactivation came after the creation.
        Assert.Equal("Active", items[0].GetProperty("field").GetString());
        Assert.Equal("Created", items[1].GetProperty("field").GetString());

        var none = await GetPageAsync(_factory.Admin, $"?table=Payment&recordId={user.Id}");
        Assert.Equal(0, none.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Admin_sees_only_own_school_and_SuperAdmin_sees_all()
    {
        // A SuperAdmin-only event with no school: a failed login for an unknown username.
        using var anonymous = _factory.CreateAnonymousClient();
        var unknown = $"ghost.{Guid.NewGuid():N}"[..20];
        await anonymous.PostAsJsonAsync("/api/auth/login", new { username = unknown, password = "Whatever#1" });

        var admin = await GetPageAsync(_factory.Admin, $"?pageSize=200&recordId={unknown}");
        Assert.Equal(0, admin.GetProperty("total").GetInt32());
        var adminAll = await GetPageAsync(_factory.Admin, "?pageSize=200");
        Assert.All(adminAll.GetProperty("items").EnumerateArray(), i => Assert.Equal(ApiFactory.SeedSchoolId, i.GetProperty("schoolId").GetString()));

        var superAdmin = await GetPageAsync(_factory.SuperAdmin, $"?recordId={unknown}");
        Assert.Equal(1, superAdmin.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Staff_gets_403()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.Staff.GetAsync("/api/audit-log?page=1&pageSize=10")).StatusCode);
    }
}
