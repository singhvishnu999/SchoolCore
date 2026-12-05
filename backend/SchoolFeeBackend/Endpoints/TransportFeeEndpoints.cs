using Microsoft.AspNetCore.Builder;
using System.Security.Claims;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class TransportFeeEndpoints
{
    public static WebApplication MapTransportFeeEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/transport-fees", async (TransportFeeService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetTransportFeesAsync(schoolId));
        });

        api.MapPost("/transport-fees", async (TransportFeeCreateRequest request, TransportFeeService service, ClaimsPrincipal userPrincipal) =>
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
            return Results.Created("/api/transport-fees", await service.CreateTransportFeeAsync(effectiveSchoolId, request));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPut("/transport-fees/{id}", async (string id, TransportFeeUpdateRequest request, TransportFeeService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var existing = await service.GetTransportFeesAsync(schoolId);
            if (!existing.Any(f => f.Id == id)) return Results.NotFound();
            var dto = await service.UpdateTransportFeeAsync(id, request);
            return dto is not null ? Results.Ok(dto) : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
}
