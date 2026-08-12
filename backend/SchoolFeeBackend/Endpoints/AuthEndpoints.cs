using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class AuthEndpoints
{
    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/login", async Task<IResult> (LoginRequest request, AuthService authService, RateLimitService rateLimitService, HttpContext httpContext, JwtSettings jwtSettings) =>
        {
            var key = $"login:{request.Username?.Trim().ToLowerInvariant() ?? "unknown"}";
            if (!rateLimitService.IsAllowed(key))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            var response = await authService.LoginAsync(request);
            if (response is null)
            {
                return Results.Unauthorized();
            }

            httpContext.Response.Cookies.Append("auth_token", response.Token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = !app.Environment.IsDevelopment(),
                Path = "/",
                Expires = DateTimeOffset.UtcNow.AddMinutes(jwtSettings.ExpireMinutes),
            });

            return Results.Ok(new { user = response.User });
        })
        .AddRequestValidation()
        .WithName("Login")
        .WithTags("Authentication");

        app.MapGet("/api/auth/me", (ClaimsPrincipal user) =>
        {
            if (user.Identity?.IsAuthenticated != true)
            {
                return Results.Unauthorized();
            }

            var authUser = new AuthUserDto(
                user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? string.Empty,
                user.Identity.Name ?? user.FindFirstValue("unique_name") ?? string.Empty,
                user.FindFirstValue(ClaimTypes.Role) ?? "Staff",
                user.FindFirstValue("schoolId"),
                null);

            return Results.Ok(new { user = authUser });
        })
        .RequireAuthorization()
        .WithName("GetCurrentUser")
        .WithTags("Authentication");

        app.MapPost("/api/auth/logout", (HttpContext httpContext) =>
        {
            httpContext.Response.Cookies.Delete("auth_token", new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = !app.Environment.IsDevelopment(),
                Path = "/",
            });

            return Results.Ok(new { success = true });
        })
        .WithName("Logout")
        .WithTags("Authentication");

        return app;
    }
}

