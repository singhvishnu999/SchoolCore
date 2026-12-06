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

        api.MapGet("/fee-structures", async (FeeStructureService service, ClaimsPrincipal userPrincipal)
            => Results.Ok(await service.GetFeeStructuresAsync(TenantScope.From(userPrincipal))));

        // schoolId in the body: SuperAdmin picks the school; anyone else may only name their own school (else 403).
        api.MapPost("/fee-structures", async (FeeStructureCreateRequest request, FeeStructureService service, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(request.SchoolId, out var scope))
            {
                return Results.Forbid();
            }

            if (scope.SchoolId is null)
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }

            if (await service.FeeStructureExistsAsync(scope.SchoolId, request.ClassId))
            {
                return Results.BadRequest(new { errors = new { classId = new[] { "A fee structure already exists for this class." } } });
            }

            return Results.Created("/api/fee-structures", await service.CreateFeeStructureAsync(scope, request));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPut("/fee-structures/{id}", async (string id, FeeStructureUpdateRequest request, FeeStructureService service, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var dto = await service.UpdateFeeStructureAsync(id, request, TenantScope.From(userPrincipal));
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
            var deleted = await service.DeleteFeeStructureAsync(id, TenantScope.From(userPrincipal));
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
}
