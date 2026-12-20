using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class ReferenceEndpoints
{
    public static WebApplication MapReferenceEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // Admin and Staff see only their own school; another school's id answers 404 (never 403), so it is not confirmed.
        api.MapGet("/schools", async (ReferenceService referenceService, ClaimsPrincipal userPrincipal)
            => Results.Ok(await referenceService.GetSchoolsAsync(TenantScope.From(userPrincipal))))
            .WithName("ListSchools")
            .WithTags("Schools")
            .Produces<List<SchoolDto>>();

        api.MapGet("/schools/{id}", async (string id, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var school = await referenceService.GetSchoolAsync(id, TenantScope.From(userPrincipal));
            return school is not null ? Results.Ok(school) : Results.NotFound();
        })
        .WithName("GetSchool")
        .WithTags("Schools")
        .Produces<SchoolDto>()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/schools", async (SchoolCreateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).IsSuperAdmin)
            {
                return Results.Forbid();
            }

            if (ReferenceService.ValidateAcademicYear(request.CurrentAcademicYear) is { } academicYearError)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["CurrentAcademicYear"] = new[] { academicYearError } });
            }

            // Blank: the default prefix (initials of the name) is assigned.
            if (!string.IsNullOrWhiteSpace(request.ReceiptPrefix) && ReceiptPrefixes.Validate(request.ReceiptPrefix) is { } prefixError)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["ReceiptPrefix"] = new[] { prefixError } });
            }

            try
            {
                var school = await referenceService.CreateSchoolAsync(request);
                return Results.Created($"/api/schools/{school.Id}", school);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .WithName("CreateSchool")
        .WithTags("Schools")
        .Produces<SchoolDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

        // SuperAdmin: any school. Admin: only their own school. Staff: 403 for their own school, 404 for any other.
        api.MapPut("/schools/{id}", async (string id, SchoolUpdateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var scope = TenantScope.From(userPrincipal);
            if (!scope.CanAccess(id))
            {
                return Results.NotFound();
            }

            if (!scope.IsSuperAdmin && scope.Role != UserPermissions.Admin)
            {
                return Results.Forbid();
            }

            // Activating/suspending a school is a SuperAdmin decision: an Admin may resend the current status, not change it.
            if (!scope.IsSuperAdmin)
            {
                var current = await referenceService.GetSchoolAsync(id, scope);
                if (current is null)
                {
                    return Results.NotFound();
                }

                if (!string.Equals(request.Status?.Trim(), current.Status?.Trim(), StringComparison.Ordinal))
                {
                    return Results.Problem(
                        detail: "Only a SuperAdmin can change a school's status.",
                        statusCode: StatusCodes.Status403Forbidden);
                }

                // Receipt numbering is a SuperAdmin decision too: omitted (null) or the current prefix is accepted.
                if (!string.IsNullOrWhiteSpace(request.ReceiptPrefix)
                    && !string.Equals(ReceiptPrefixes.Normalize(request.ReceiptPrefix), current.ReceiptPrefix, StringComparison.Ordinal))
                {
                    return Results.Problem(
                        detail: "Only a SuperAdmin can change a school's receipt prefix.",
                        statusCode: StatusCodes.Status403Forbidden);
                }
            }

            if (ReferenceService.ValidateAcademicYear(request.CurrentAcademicYear) is { } academicYearError)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["CurrentAcademicYear"] = new[] { academicYearError } });
            }

            // Blank keeps the current prefix.
            if (!string.IsNullOrWhiteSpace(request.ReceiptPrefix) && ReceiptPrefixes.Validate(request.ReceiptPrefix) is { } prefixError)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["ReceiptPrefix"] = new[] { prefixError } });
            }

            try
            {
                var school = await referenceService.UpdateSchoolAsync(id, request, scope);
                return school is not null ? Results.Ok(school) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .WithName("UpdateSchool")
        .WithTags("Schools")
        .Produces<SchoolDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

        api.MapDelete("/schools/{id}", async (string id, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var deleted = await referenceService.DeleteSchoolAsync(id, TenantScope.From(userPrincipal));
                return deleted ? Results.Ok(new SuccessResponse(true)) : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                // Refused for every non-SuperAdmin before the id is looked up, so nothing about the school is revealed.
                return Results.Forbid();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .WithName("DeleteSchool")
        .WithTags("Schools")
        .Produces<SuccessResponse>()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

        api.MapGet("/students/classes", async (ReferenceService referenceService, ClaimsPrincipal userPrincipal)
            => Results.Ok(await referenceService.GetClassesAsync(TenantScope.From(userPrincipal))))
            .WithName("ListClasses")
            .WithTags("Classes")
            .Produces<List<ClassRoom>>();

        // schoolId in the body: SuperAdmin picks the school; anyone else may only name their own school (else 403).
        api.MapPost("/students/classes", async (ClassRoomCreateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(request.SchoolId, out var scope))
            {
                return Results.Forbid();
            }

            if (scope.SchoolId is null)
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }

            try
            {
                var classroom = await referenceService.CreateClassAsync(scope, request);
                return Results.Created($"/api/students/classes/{classroom.Id}", classroom);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("CreateClass")
        .WithTags("Classes")
        .Produces<ClassRoom>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

        api.MapPut("/students/classes/{id}", async (string id, ClassRoomUpdateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var classroom = await referenceService.UpdateClassAsync(id, request, TenantScope.From(userPrincipal));
                return classroom is not null ? Results.Ok(classroom) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("UpdateClass")
        .WithTags("Classes")
        .Produces<ClassRoom>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

        api.MapDelete("/students/classes/{id}", async (string id, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var deleted = await referenceService.DeleteClassAsync(id, TenantScope.From(userPrincipal));
                return deleted ? Results.Ok(new SuccessResponse(true)) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("DeleteClass")
        .WithTags("Classes")
        .Produces<SuccessResponse>()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

        return app;
    }
}
