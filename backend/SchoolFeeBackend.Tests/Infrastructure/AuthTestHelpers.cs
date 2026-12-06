using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Infrastructure;

/// <summary>Helpers for auth/session tests: throwaway users and raw tokens (so revocation can be tested without cookie handling).</summary>
public static class AuthTestHelpers
{
    public const string DefaultPassword = "Initial#Pass1";

    public sealed record TestUser(string Id, string Username, string Password);

    /// <summary>Creates a fresh user through the API as <paramref name="creator"/> (Admins always create in their own school).</summary>
    public static async Task<TestUser> CreateUserAsync(HttpClient creator, string role = "Staff", string? schoolId = null, string password = DefaultPassword)
    {
        var username = $"u.{Guid.NewGuid():N}"[..22];
        var response = await creator.PostAsJsonAsync("/api/users", new { username, role, schoolId, password });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        var body = await ReadJsonAsync(response);
        return new TestUser(body.GetProperty("id").GetString()!, username, password);
    }

    /// <summary>Logs in and returns the JWT from the auth cookie, without keeping it in any client.</summary>
    public static async Task<string> LoginTokenAsync(WebApplicationFactory<Program> factory, string username, string password)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return ReadAuthCookie(response) ?? throw new InvalidOperationException("Login did not set the auth cookie.");
    }

    public static string? ReadAuthCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return null;
        }

        var cookie = cookies.FirstOrDefault(c => c.StartsWith("auth_token=", StringComparison.Ordinal));
        var value = cookie?.Split(';')[0]["auth_token=".Length..];
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>A client that sends <paramref name="token"/> as a bearer token on every request and ignores cookies.</summary>
    public static HttpClient BearerClient(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static JwtSecurityToken ReadJwt(string token) => new JwtSecurityTokenHandler().ReadJwtToken(token);
}
