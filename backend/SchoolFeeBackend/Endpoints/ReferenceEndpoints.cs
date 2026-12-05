using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class ReferenceEndpoints
{
    public static WebApplication MapReferenceEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/schools", async (ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var schools = await referenceService.GetSchoolsAsync(roleClaim, schoolId);
            // Only a SuperAdmin may list every school; all other roles see only their own school.
            if (roleClaim != "SuperAdmin")
            {
                schools = schools.Where(s => s.Id == schoolId).ToList();
            }

            return Results.Ok(schools);
        });

        api.MapPost("/schools", async (SchoolCreateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            if (roleClaim != "SuperAdmin")
            {
                return Results.Forbid();
            }

            var school = await referenceService.CreateSchoolAsync(request);
            return Results.Created($"/api/schools/{school.Id}", school);
        });

        api.MapPut("/schools/{id}", async (string id, SchoolUpdateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            if (roleClaim != "SuperAdmin" && !(roleClaim == "Admin" && schoolClaim == id))
            {
                return Results.Forbid();
            }

            var school = await referenceService.UpdateSchoolAsync(id, request);
            return school is not null ? Results.Ok(school) : Results.NotFound();
        });

        api.MapDelete("/schools/{id}", async (string id, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            try
            {
                var deleted = await referenceService.DeleteSchoolAsync(id, roleClaim);
                return deleted ? Results.Ok(new { success = true }) : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });

        api.MapGet("/students/classes", async (ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await referenceService.GetClassesAsync(schoolId));
        });

        api.MapPost("/students/classes", async (ClassRoomCreateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            if (roleClaim == "Admin" && request.SchoolId is not null && request.SchoolId != schoolId)
            {
                return Results.Forbid();
            }

            if (string.IsNullOrWhiteSpace(schoolId) && string.IsNullOrWhiteSpace(request.SchoolId))
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }

            try
            {
                var classroom = await referenceService.CreateClassAsync(roleClaim, schoolId, schoolId ?? request.SchoolId!, request);
                return Results.Created($"/api/students/classes/{classroom.Id}", classroom);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPut("/students/classes/{id}", async (string id, ClassRoomUpdateRequest request, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            try
            {
                var classroom = await referenceService.UpdateClassAsync(id, request, roleClaim, schoolId);
                return classroom is not null ? Results.Ok(classroom) : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapDelete("/students/classes/{id}", async (string id, ReferenceService referenceService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            try
            {
                var deleted = await referenceService.DeleteClassAsync(id, roleClaim, schoolId);
                return deleted ? Results.Ok(new { success = true }) : Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { message = ex.Message });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
}
