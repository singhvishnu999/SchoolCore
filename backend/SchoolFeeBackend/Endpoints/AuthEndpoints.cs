using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class AuthEndpoints
{
    public const string AuthCookieName = "auth_token";

    /// <summary>Default failed-login budget per client IP per 10 minutes (config: LoginThrottle:MaxFailedAttemptsPerIp).</summary>
    public const int DefaultMaxFailedLoginsPerIp = 50;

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

            // Per client IP, only failures count, so a school's shared NAT address is not locked out by normal use.
            // RemoteIpAddress is the TCP peer unless ReverseProxy:Enabled turns on forwarded-header processing (Program.cs).
            var ipKey = $"login-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
            var maxFailuresPerIp = app.Configuration.GetValue("LoginThrottle:MaxFailedAttemptsPerIp", DefaultMaxFailedLoginsPerIp);
            if (rateLimitService.IsBlocked(ipKey, maxFailuresPerIp))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            var key = $"login:{request.Username?.Trim().ToLowerInvariant() ?? "unknown"}";
            if (!rateLimitService.IsAllowed(key))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            var response = await authService.LoginAsync(request);
            if (response is null)
            {
                rateLimitService.RegisterFailure(ipKey);
                return Results.Unauthorized();
            }

            AppendAuthCookie(httpContext, response.Token, jwtSettings, app.Environment.IsDevelopment());
            return Results.Ok(new AuthUserResponse(response.User));
        })
        .AddRequestValidation()
        .WithName("Login")
        .WithTags("Authentication")
        .Produces<AuthUserResponse>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapGet("/api/auth/me", async Task<IResult> (ClaimsPrincipal user, AuthService authService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            var authUser = string.IsNullOrWhiteSpace(userId) ? null : await authService.GetAuthUserAsync(userId);
            return authUser is null ? Results.Unauthorized() : Results.Ok(new AuthUserResponse(authUser));
        })
        .RequireAuthorization()
        .WithName("GetCurrentUser")
        .WithTags("Authentication")
        .Produces<AuthUserResponse>()
        .ProducesProblem(StatusCodes.Status401Unauthorized);

        app.MapPost("/api/auth/change-password", async Task<IResult> (ChangePasswordRequest request, ClaimsPrincipal user, AuthService authService, RateLimitService rateLimitService, HttpContext httpContext, JwtSettings jwtSettings) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Results.Unauthorized();
            }

            // Bounds guessing of the current password with a stolen session.
            if (!rateLimitService.IsAllowed($"change-password:{userId}"))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            var result = await authService.ChangePasswordAsync(userId, request);
            if (!result.Success)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { [result.ErrorKey] = new[] { result.Error! } });
            }

            // The stamp was rotated, which logs out every session including this one; re-issue this session's cookie.
            AppendAuthCookie(httpContext, result.Token!, jwtSettings, app.Environment.IsDevelopment());
            return Results.NoContent();
        })
        .RequireAuthorization()
        .AddRequestValidation()
        .WithName("ChangePassword")
        .WithTags("Authentication")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapPost("/api/auth/logout", async (HttpContext httpContext, AuthService authService, JwtSettings jwtSettings) =>
        {
            // Revoke only the token presented by this client (other devices stay signed in). The endpoint is anonymous,
            // but authentication still runs, so a valid token has populated HttpContext.User here.
            var jti = httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Jti);
            if (httpContext.User.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(jti))
            {
                var expiresAt = long.TryParse(httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Exp), out var exp)
                    ? DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime
                    : DateTime.UtcNow.AddMinutes(jwtSettings.ExpireMinutes);
                await authService.RevokeTokenAsync(jti, expiresAt, httpContext.RequestAborted);
            }

            httpContext.Response.Cookies.Delete(AuthCookieName, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = !app.Environment.IsDevelopment(),
                Path = "/",
            });

            return Results.Ok(new SuccessResponse(true));
        })
        .WithName("Logout")
        .WithTags("Authentication")
        .Produces<SuccessResponse>();

        return app;
    }

    private static void AppendAuthCookie(HttpContext httpContext, string token, JwtSettings jwtSettings, bool isDevelopment)
    {
        httpContext.Response.Cookies.Append(AuthCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = !isDevelopment,
            Path = "/",
            Expires = DateTimeOffset.UtcNow.AddMinutes(jwtSettings.ExpireMinutes),
        });
    }
}
