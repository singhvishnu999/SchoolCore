using Microsoft.AspNetCore.Builder;
using System.Security.Claims;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class DashboardEndpoints
{
    public static WebApplication MapDashboardEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Dashboards")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Optional ?schoolId= narrows a SuperAdmin's dashboards to one school; anyone else always gets their own school
        // and may only pass their own school id (any other value: 403).
        api.MapGet("/dashboards/executive", async (string? schoolId, DashboardService service, ClaimsPrincipal userPrincipal)
            => TenantScope.From(userPrincipal).TryNarrow(schoolId, out var scope)
                ? Results.Ok(await service.GetExecutiveAsync(scope))
                : Results.Forbid())
            .WithName("GetExecutiveDashboard")
            .Produces<ExecutiveDashboardDto>();

        api.MapGet("/dashboards/defaulters", async (string? schoolId, DashboardService service, ClaimsPrincipal userPrincipal)
            => TenantScope.From(userPrincipal).TryNarrow(schoolId, out var scope)
                ? Results.Ok(await service.GetDefaultersAsync(scope))
                : Results.Forbid())
            .WithName("ListDefaulters")
            .Produces<List<DefaulterDto>>();

        api.MapGet("/dashboards/concessions", async (string? schoolId, DashboardService service, ClaimsPrincipal userPrincipal)
            => TenantScope.From(userPrincipal).TryNarrow(schoolId, out var scope)
                ? Results.Ok(await service.GetConcessionsAsync(scope))
                : Results.Forbid())
            .WithName("ListConcessions")
            .Produces<List<ConcessionDto>>();

        return app;
    }
}

