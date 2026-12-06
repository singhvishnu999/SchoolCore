using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuthSessionTests
{
    private readonly ApiFactory _factory;

    public AuthSessionTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tokens_carry_a_jti_and_the_users_security_stamp()
    {
        var user = await CreateUserAsync(_factory.Admin);
        var first = ReadJwt(await LoginTokenAsync(_factory, user.Username, user.Password));
        var second = ReadJwt(await LoginTokenAsync(_factory, user.Username, user.Password));

        var stamp = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());
        Assert.False(string.IsNullOrWhiteSpace(stamp));
        Assert.Equal(stamp, first.Claims.Single(c => c.Type == "sstamp").Value);
        Assert.False(string.IsNullOrWhiteSpace(first.Id));
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task Logout_revokes_only_the_current_token()
    {
        var user = await CreateUserAsync(_factory.Admin);
        var loggedOutToken = await LoginTokenAsync(_factory, user.Username, user.Password);
        var otherDeviceToken = await LoginTokenAsync(_factory, user.Username, user.Password);
        using var loggedOut = BearerClient(_factory, loggedOutToken);
        using var otherDevice = BearerClient(_factory, otherDeviceToken);
        await AssertStatusAsync(await loggedOut.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        await AssertStatusAsync(await loggedOut.PostAsync("/api/auth/logout", null), HttpStatusCode.OK);

        // The exact token is rejected even when replayed (not just because the cookie was cleared)...
        Assert.Equal(HttpStatusCode.Unauthorized, (await loggedOut.GetAsync("/api/auth/me")).StatusCode);
        // ...while the same user's other session keeps working.
        await AssertStatusAsync(await otherDevice.GetAsync("/api/auth/me"), HttpStatusCode.OK);

        var jti = ReadJwt(loggedOutToken).Id;
        var revoked = await _factory.WithDbAsync(db => db.RevokedTokens.SingleAsync(r => r.Jti == jti));
        Assert.True(revoked.ExpiresAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task Logout_with_a_cookie_session_revokes_the_cookie_token()
    {
        var user = await CreateUserAsync(_factory.Admin);
        using var client = _factory.CreateAnonymousClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = user.Username, password = user.Password });
        await AssertStatusAsync(login, HttpStatusCode.OK);
        var token = ReadAuthCookie(login)!;

        await AssertStatusAsync(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.OK);

        using var replay = BearerClient(_factory, token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_without_a_session_still_succeeds()
    {
        using var client = _factory.CreateAnonymousClient();
        await AssertStatusAsync(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Logout_prunes_expired_revocations()
    {
        var expiredJti = $"expired-{Guid.NewGuid():N}";
        await _factory.WithDbAsync(async db =>
        {
            db.RevokedTokens.Add(new SchoolFeeBackend.Entities.RevokedToken { Jti = expiredJti, ExpiresAt = DateTime.UtcNow.AddHours(-1) });
            await db.SaveChangesAsync();
        });

        var user = await CreateUserAsync(_factory.Admin);
        using var client = BearerClient(_factory, await LoginTokenAsync(_factory, user.Username, user.Password));
        await AssertStatusAsync(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.OK);

        Assert.False(await _factory.WithDbAsync(db => db.RevokedTokens.AnyAsync(r => r.Jti == expiredJti)));
    }

    [Fact]
    public async Task Reactivating_a_user_does_not_revive_tokens_issued_before_deactivation()
    {
        var user = await CreateUserAsync(_factory.Admin);
        using var oldSession = BearerClient(_factory, await LoginTokenAsync(_factory, user.Username, user.Password));

        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = false }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = true }), HttpStatusCode.NoContent);

        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/auth/me")).StatusCode);
        await _factory.LoginClientAsync(user.Username, user.Password);
    }

    [Fact]
    public async Task Role_change_rotates_the_security_stamp()
    {
        var user = await CreateUserAsync(_factory.Admin);
        using var oldSession = BearerClient(_factory, await LoginTokenAsync(_factory, user.Username, user.Password));
        var before = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());

        await _factory.WithDbAsync(async db =>
        {
            var entity = await db.AppUsers.SingleAsync(u => u.Id == user.Id);
            entity.Role = "Admin";
            await db.SaveChangesAsync();
            entity.Role = "Staff";
            await db.SaveChangesAsync();
        });

        var after = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());
        Assert.NotEqual(before, after);
        // Same role as when the token was issued, but the stamp no longer matches.
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Login_and_me_return_the_schools_current_academic_year()
    {
        var expected = await _factory.WithDbAsync(db => db.Schools.Where(s => s.Id == ApiFactory.SeedSchoolId).Select(s => s.CurrentAcademicYear).SingleAsync());
        Assert.False(string.IsNullOrWhiteSpace(expected));

        var user = await CreateUserAsync(_factory.Admin);
        using var client = _factory.CreateAnonymousClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = user.Username, password = user.Password });
        await AssertStatusAsync(login, HttpStatusCode.OK);
        var loginUser = (await ReadJsonAsync(login)).GetProperty("user");
        Assert.Equal(expected, loginUser.GetProperty("currentAcademicYear").GetString());
        Assert.Equal("Rohtas Public School", loginUser.GetProperty("schoolName").GetString());

        var me = (await ReadJsonAsync(await client.GetAsync("/api/auth/me"))).GetProperty("user");
        Assert.Equal(expected, me.GetProperty("currentAcademicYear").GetString());
        Assert.Equal(user.Id, me.GetProperty("id").GetString());
        Assert.Equal(user.Username, me.GetProperty("username").GetString());
        Assert.Equal("Staff", me.GetProperty("role").GetString());
    }

    [Fact]
    public async Task SuperAdmin_without_a_school_has_no_academic_year()
    {
        var me = (await ReadJsonAsync(await _factory.SuperAdmin.GetAsync("/api/auth/me"))).GetProperty("user");
        Assert.Equal(JsonValueKind.Null, me.GetProperty("currentAcademicYear").ValueKind);
        Assert.Equal(JsonValueKind.Null, me.GetProperty("schoolName").ValueKind);
    }

    [Fact]
    public async Task Failed_logins_are_throttled_per_client_ip_and_forwarded_headers_are_ignored_by_default()
    {
        var user = await CreateUserAsync(_factory.Admin);
        var throttledIp = $"203.0.113.{Random.Shared.Next(1, 250)}";
        var otherIp = $"198.51.100.{Random.Shared.Next(1, 250)}";

        await using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LoginThrottle:MaxFailedAttemptsPerIp", "5");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>());
        });

        async Task<HttpStatusCode> LoginAsync(string ip, string username, string password, string? forwardedFor = null)
        {
            using var client = factory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { username, password }) };
            request.Headers.Add(TestRemoteIpStartupFilter.Header, ip);
            if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
            return (await client.SendAsync(request)).StatusCode;
        }

        // Five failures from one IP, spread over unknown usernames so the per-username limit is never what blocks. A
        // spoofed X-Forwarded-For must not give each attempt a fresh budget (ReverseProxy:Enabled is off).
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(throttledIp, $"nobody.{Guid.NewGuid():N}", "Wrong#Pass1", forwardedFor: $"192.0.2.{i + 1}"));
        }

        // Even correct credentials are refused from that IP now...
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginAsync(throttledIp, user.Username, user.Password, forwardedFor: "192.0.2.200"));
        // ...but the same account can still sign in from another client.
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(otherIp, user.Username, user.Password));
    }

    [Fact]
    public async Task Successful_logins_do_not_count_against_the_ip_limit()
    {
        var ip = $"192.0.2.{Random.Shared.Next(1, 250)}";
        await using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LoginThrottle:MaxFailedAttemptsPerIp", "2");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>());
        });

        for (var i = 0; i < 4; i++)
        {
            var user = await CreateUserAsync(_factory.Admin);
            using var client = factory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { username = user.Username, password = user.Password }) };
            request.Headers.Add(TestRemoteIpStartupFilter.Header, ip);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        }
    }

    /// <summary>TestServer has no real TCP peer; this sets Connection.RemoteIpAddress from a test-only header.</summary>
    private sealed class TestRemoteIpStartupFilter : IStartupFilter
    {
        public const string Header = "X-Test-Remote-IP";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(Header, out var value) && IPAddress.TryParse(value.ToString(), out var ip))
                {
                    context.Connection.RemoteIpAddress = ip;
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
