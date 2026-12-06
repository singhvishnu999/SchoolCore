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

        api.MapGet("/charge-rules", async (ChargeRuleService service, ClaimsPrincipal userPrincipal)
            => Results.Ok(await service.GetChargeRulesAsync(TenantScope.From(userPrincipal))));

        // schoolId in the body: SuperAdmin picks the school; anyone else may only name their own school (else 403).
        api.MapPost("/charge-rules", async (ChargeRuleCreateRequest request, ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(request.SchoolId, out var scope))
            {
                return Results.Forbid();
            }

            if (scope.SchoolId is null && string.IsNullOrWhiteSpace(request.ClassId))
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }

            return Results.Created("/api/charge-rules", await service.CreateChargeRuleAsync(scope, request));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPut("/charge-rules/{id}", async (string id, ChargeRuleCreateRequest request, ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
        {
            var tenant = TenantScope.From(userPrincipal);
            if (!tenant.TryNarrow(request.SchoolId, out var target))
            {
                return Results.Forbid();
            }

            var updated = await service.UpdateChargeRuleAsync(id, tenant, target.SchoolId, request);
            return updated is not null ? Results.Ok(updated) : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapDelete("/charge-rules/{id}", async (string id, ChargeRuleService service, ClaimsPrincipal userPrincipal) =>
        {
            var deleted = await service.DeleteChargeRuleAsync(id, TenantScope.From(userPrincipal));
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        // Charge types are global (shared by every school): anyone may read them, only a SuperAdmin may add or delete one.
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
        // A new type appears in every school's lists, so a school Admin must not be able to add one.
        .RequireAuthorization("RequireSuperAdmin");

        api.MapDelete("/charge-types/{id}", async (string id, ChargeRuleService service) =>
        {
            try
            {
                var deleted = await service.DeleteChargeTypeAsync(id);
                return deleted ? Results.NoContent() : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { message = ex.Message });
            }
        })
        // Charge types are shared by every school, so only a SuperAdmin may delete them.
        .RequireAuthorization("RequireSuperAdmin");

        return app;
    }
}
