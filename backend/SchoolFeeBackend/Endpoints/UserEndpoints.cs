using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class UserEndpoints
{
    public static WebApplication MapUserEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/users", async (UserService service, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetUsersAsync(roleClaim, schoolClaim));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPost("/users", async (UserCreateRequest request, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;

            if (roleClaim == "Admin")
            {
                request = request with { SchoolId = schoolClaim };
            }

            // UserService trims the role, so compare the trimmed value (" SuperAdmin" must not slip past this check).
            if (roleClaim != "SuperAdmin" && request.Role?.Trim() == "SuperAdmin")
            {
                return Results.Forbid();
            }

            try
            {
                var user = await service.CreateUserAsync(request);
                return Results.Created($"/api/users/{user.Id}", user);
            }
            catch (ValidationException validationException)
            {
                return CreateValidationProblem(validationException);
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPost("/users/{id}/active", async (string id, ActiveUserRequest request, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            try
            {
                var success = await service.SetActiveAsync(id, request.Active, roleClaim, schoolClaim);
                return success ? Results.NoContent() : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapDelete("/users/{id}", async (string id, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            try
            {
                var deleted = await service.DeleteUserAsync(id, roleClaim, schoolClaim);
                return deleted ? Results.NoContent() : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
 
    private static IResult CreateValidationProblem(ValidationException validationException)
    {
        var message = validationException.Message ?? "One or more validation errors occurred.";
        var errors = new Dictionary<string, string[]>()
        {
            [GetValidationKey(message)] = new[] { message }
        };
        return Results.ValidationProblem(errors);
    }
 
    private static string GetValidationKey(string message)
    {
        var normalized = message.ToLowerInvariant();
        if (normalized.Contains("username")) return "Username";
        if (normalized.Contains("role")) return "Role";
        if (normalized.Contains("password")) return "Password";
        return string.Empty;
    }
}
