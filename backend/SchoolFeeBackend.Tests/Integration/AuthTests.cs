using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuthTests
{
    private readonly ApiFactory _factory;

    public AuthTests(ApiFactory factory) => _factory = factory;

    /// <summary>A fresh Staff account, so negative login tests never consume the seeded users' rate-limit budget.</summary>
    private async Task<(string Username, string Password)> CreateUserAsync()
    {
        var username = $"auth.{Guid.NewGuid():N}"[..20];
        const string password = "Initial#Pass1";
        var response = await _factory.Admin.PostAsJsonAsync("/api/users", new { username, role = "Staff", password });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (username, password);
    }

    [Fact]
    public async Task Login_with_correct_credentials_returns_user_and_httponly_cookie()
    {
        var (username, password) = await CreateUserAsync();
        using var client = _factory.CreateAnonymousClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });

        await AssertStatusAsync(response, HttpStatusCode.OK);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("auth_token="));
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);

        var body = await ReadJsonAsync(response);
        var user = body.GetProperty("user");
        Assert.Equal(username, user.GetProperty("username").GetString());
        Assert.Equal("Staff", user.GetProperty("role").GetString());
        Assert.Equal(ApiFactory.SeedSchoolId, user.GetProperty("schoolId").GetString());
        // The token is only delivered as an httpOnly cookie, never in the JSON body.
        Assert.False(body.TryGetProperty("token", out _));

        var me = await client.GetAsync("/api/auth/me");
        await AssertStatusAsync(me, HttpStatusCode.OK);
        Assert.Equal(username, (await ReadJsonAsync(me)).GetProperty("user").GetProperty("username").GetString());
    }

    [Fact]
    public async Task Login_with_wrong_password_returns_401_without_cookie()
    {
        var (username, _) = await CreateUserAsync();
        using var client = _factory.CreateAnonymousClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password = "Wrong#Pass1" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("auth_token=")));
    }

    [Fact]
    public async Task Login_with_unknown_user_returns_401()
    {
        using var client = _factory.CreateAnonymousClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username = $"nobody.{Guid.NewGuid():N}", password = "Whatever#1" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"username\":\"\",\"password\":\"\"}")]
    [InlineData("")]
    public async Task Login_with_empty_body_returns_400(string body)
    {
        using var client = _factory.CreateAnonymousClient();
        var response = await client.PostAsync("/api/auth/login", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_with_the_stored_bcrypt_hash_as_password_fails()
    {
        var (username, password) = await CreateUserAsync();
        var storedHash = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Username == username).Select(u => u.Password).SingleAsync());
        Assert.StartsWith("$2", storedHash);

        using var client = _factory.CreateAnonymousClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password = storedHash });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        // The real password still works, and the stored hash was not replaced.
        var ok = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        await AssertStatusAsync(ok, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Me_without_cookie_returns_401()
    {
        using var client = _factory.CreateAnonymousClient();
        var response = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_return_401_without_cookie()
    {
        using var client = _factory.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/students")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/dashboards/executive")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostPaymentAsync(client, "stu-1", 100)).StatusCode);
    }

    [Fact]
    public async Task Me_returns_seeded_roles()
    {
        var superAdmin = (await ReadJsonAsync(await _factory.SuperAdmin.GetAsync("/api/auth/me"))).GetProperty("user");
        Assert.Equal("SuperAdmin", superAdmin.GetProperty("role").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, superAdmin.GetProperty("schoolId").ValueKind);

        var admin = (await ReadJsonAsync(await _factory.Admin.GetAsync("/api/auth/me"))).GetProperty("user");
        Assert.Equal("Admin", admin.GetProperty("role").GetString());
        Assert.Equal(ApiFactory.SeedSchoolId, admin.GetProperty("schoolId").GetString());
        Assert.Equal("Rohtas Public School", admin.GetProperty("schoolName").GetString());
    }

    [Fact]
    public async Task Deactivated_user_cookie_stops_working()
    {
        var (username, password) = await CreateUserAsync();
        using var client = await _factory.LoginClientAsync(username, password);
        await AssertStatusAsync(await client.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        var userId = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Username == username).Select(u => u.Id).SingleAsync());
        var deactivate = await _factory.Admin.PostAsJsonAsync($"/api/users/{userId}/active", new { active = false });
        await AssertStatusAsync(deactivate, HttpStatusCode.NoContent);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_clears_the_cookie()
    {
        var (username, password) = await CreateUserAsync();
        using var client = await _factory.LoginClientAsync(username, password);

        await AssertStatusAsync(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
}
