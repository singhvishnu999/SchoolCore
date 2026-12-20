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
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Transport fees")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        api.MapGet("/transport-fees", async (TransportFeeService service, ClaimsPrincipal userPrincipal)
            => Results.Ok(await service.GetTransportFeesAsync(TenantScope.From(userPrincipal))))
            .WithName("ListTransportFees")
            .Produces<List<TransportFeeDto>>();

        // schoolId in the body: SuperAdmin picks the school; anyone else may only name their own school (else 403).
        api.MapPost("/transport-fees", async (TransportFeeCreateRequest request, TransportFeeService service, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(request.SchoolId, out var scope))
            {
                return Results.Forbid();
            }

            if (scope.SchoolId is null)
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }

            return Results.Created("/api/transport-fees", await service.CreateTransportFeeAsync(scope.SchoolId, request));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("CreateTransportFee")
        .Produces<TransportFeeDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden);

        api.MapPut("/transport-fees/{id}", async (string id, TransportFeeUpdateRequest request, TransportFeeService service, ClaimsPrincipal userPrincipal) =>
        {
            var dto = await service.UpdateTransportFeeAsync(id, request, TenantScope.From(userPrincipal));
            return dto is not null ? Results.Ok(dto) : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("UpdateTransportFee")
        .Produces<TransportFeeDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
