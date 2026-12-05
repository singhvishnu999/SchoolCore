using Microsoft.AspNetCore.Builder;
using System.Security.Claims;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class ChargeRuleEndpoints
{
    public static WebApplication MapChargeRuleEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/charge-rules", async (ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetChargeRulesAsync(schoolId));
        });

        api.MapPost("/charge-rules", async (ChargeRuleCreateRequest request, ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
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
            return Results.Created("/api/charge-rules", await service.CreateChargeRuleAsync(effectiveSchoolId, request));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPut("/charge-rules/{id}", async (string id, ChargeRuleCreateRequest request, ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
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
            var updated = await service.UpdateChargeRuleAsync(id, effectiveSchoolId, request);
            return updated is not null ? Results.Ok(updated) : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapDelete("/charge-rules/{id}", async (string id, ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            var deleted = await service.DeleteChargeRuleAsync(id, schoolClaim);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapGet("/charge-types", async (ChargeRuleService service) => Results.Ok(await service.GetChargeTypesAsync()));

        api.MapPost("/charge-types", async (ChargeTypeCreateRequest request, ChargeRuleService service) =>
        {
            if (await service.ChargeTypeExistsAsync(request.Name))
            {
                return Results.BadRequest(new { errors = new { name = new[] { "A charge type with this name already exists." } } });
            }

            var created = await service.CreateChargeTypeAsync(request);
            return Results.Created($"/api/charge-types/{created.Id}", created);
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapDelete("/charge-types/{id}", async (string id, ChargeRuleService service) =>
        {
            var deleted = await service.DeleteChargeTypeAsync(id);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        // Charge types are shared by every school, so only a SuperAdmin may delete them.
        .RequireAuthorization("RequireSuperAdmin");

        return app;
    }
}
