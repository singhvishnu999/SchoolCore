using Microsoft.AspNetCore.Builder;
using System.Security.Claims;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class FeeStructureEndpoints
{
    public static WebApplication MapFeeStructureEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/fee-structures", async (FeeStructureService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetFeeStructuresAsync(schoolId));
        });
        api.MapPost("/fee-structures", async (FeeStructureCreateRequest request, FeeStructureService service, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            if (roleClaim == "Admin" && request.SchoolId is not null && request.SchoolId != schoolClaim)
            {
                return Results.Forbid();
            }
            var effectiveSchoolId = schoolClaim ?? request.SchoolId;
            if (string.IsNullOrWhiteSpace(effectiveSchoolId))
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }
            if (await service.FeeStructureExistsAsync(effectiveSchoolId, request.ClassId))
            {
                return Results.BadRequest(new { errors = new { classId = new[] { "A fee structure already exists for this class." } } });
            }
            return Results.Created("/api/fee-structures", await service.CreateFeeStructureAsync(effectiveSchoolId, request));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");
        api.MapPut("/fee-structures/{id}", async (string id, FeeStructureUpdateRequest request, FeeStructureService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var existing = await service.GetFeeStructuresAsync(schoolId);
            if (!existing.Any(f => f.Id == id)) return Results.NotFound();
            try
            {
                var dto = await service.UpdateFeeStructureAsync(id, request);
                return dto is not null ? Results.Ok(dto) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { errors = new { classId = new[] { ex.Message } } });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");
        api.MapDelete("/fee-structures/{id}", async (string id, FeeStructureService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var deleted = await service.DeleteFeeStructureAsync(id, schoolId);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
}
