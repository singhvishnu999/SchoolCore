using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class AuthEndpoints
{
    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/login", async Task<IResult> (LoginRequest request, AuthService authService, RateLimitService rateLimitService, HttpContext httpContext, JwtSettings jwtSettings) =>
        {
            // DataAnnotations on positional record parameters are not enforced, so bound the input here
            // (it is used as a rate-limit key and written to the audit log).
            if (request.Username?.Length > 100 || request.Password?.Length > 100)
            {
                return Results.Unauthorized();
            }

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

        app.MapGet("/api/auth/me", async Task<IResult> (ClaimsPrincipal user, SchoolFeeContext db) =>
        {
            if (user.Identity?.IsAuthenticated != true)
            {
                return Results.Unauthorized();
            }

            var schoolId = user.FindFirstValue("schoolId");
            var schoolName = schoolId is null ? null : await db.Schools
                .Where(school => school.Id == schoolId)
                .Select(school => school.Name)
                .SingleOrDefaultAsync();

            var authUser = new AuthUserDto(
                user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? string.Empty,
                user.Identity.Name ?? user.FindFirstValue("unique_name") ?? string.Empty,
                user.FindFirstValue(ClaimTypes.Role) ?? "Staff",
                schoolId,
                schoolName);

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

