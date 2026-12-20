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
        // Every route needs Admin or SuperAdmin.
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Users")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Admin: only users of their own school (never SuperAdmins). Any by-id route below answers 404 for a user the actor
        // cannot see (another school's user, or a SuperAdmin for an Admin) and 403 for a visible user it may not manage.
        api.MapGet("/users", async (UserService service, ClaimsPrincipal userPrincipal)
            => Results.Ok(await service.GetUsersAsync(TenantScope.From(userPrincipal))))
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("ListUsers")
        .Produces<List<UserDto>>();

        api.MapPost("/users", async (UserCreateRequest request, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var user = await service.CreateUserAsync(request, UserActor.FromPrincipal(userPrincipal));
                return Results.Created($"/api/users/{user.Id}", user);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (ValidationException validationException)
            {
                return CreateValidationProblem(validationException);
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("CreateUser")
        .Produces<UserDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem();

        // Role / school / remarks edit. Permissions: UserPermissions; 400 errors are keyed "role", "schoolId" or "general".
        api.MapPut("/users/{id}", async (string id, UserUpdateRequest request, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var user = await service.UpdateUserAsync(id, request, UserActor.FromPrincipal(userPrincipal));
                return user is null ? Results.NotFound() : Results.Ok(user);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (ValidationException validationException)
            {
                var key = validationException.ValidationResult.MemberNames.FirstOrDefault() ?? "general";
                return Results.ValidationProblem(new Dictionary<string, string[]> { [key] = new[] { validationException.Message } });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("UpdateUser")
        .Produces<UserDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/users/{id}/active", async (string id, ActiveUserRequest request, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var success = await service.SetActiveAsync(id, request.Active, UserActor.FromPrincipal(userPrincipal));
                return success ? Results.NoContent() : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (ValidationException validationException)
            {
                // Self-deactivation / last active SuperAdmin: reported under the same "general" key as other business-rule errors.
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["general"] = new[] { validationException.Message } });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("SetUserActive")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/users/{id}/reset-password", async (string id, ResetPasswordRequest request, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var success = await service.ResetPasswordAsync(id, request.NewPassword, UserActor.FromPrincipal(userPrincipal));
                return success ? Results.NoContent() : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (ValidationException validationException)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = new[] { validationException.Message } });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("ResetUserPassword")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapDelete("/users/{id}", async (string id, UserService service, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var deleted = await service.DeleteUserAsync(id, UserActor.FromPrincipal(userPrincipal));
                return deleted ? Results.NoContent() : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (ValidationException validationException)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["general"] = new[] { validationException.Message } });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("DeleteUser")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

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
