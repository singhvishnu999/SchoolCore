using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class AuditLogEndpoints
{
    public static WebApplication MapAuditLogEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();
        api.MapGet("/audit-log", async (AuditLogService service, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return Results.Ok(await service.GetAuditLogEntriesAsync(roleClaim, schoolId));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");
        return app;
    }
}
