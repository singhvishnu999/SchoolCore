using Microsoft.AspNetCore.Builder;
using System.Security.Claims;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class DashboardEndpoints
{
    public static WebApplication MapDashboardEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/dashboards/executive", async (DashboardService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetExecutiveAsync(schoolId));
        });

        api.MapGet("/dashboards/defaulters", async (DashboardService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetDefaultersAsync(schoolId));
        });

        api.MapGet("/dashboards/concessions", async (DashboardService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetConcessionsAsync(schoolId));
        });

        return app;
    }
}

