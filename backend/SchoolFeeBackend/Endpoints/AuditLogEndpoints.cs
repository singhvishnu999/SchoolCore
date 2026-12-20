using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class AuditLogEndpoints
{
    public static WebApplication MapAuditLogEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        // GET /api/audit-log?page=1&pageSize=50&table=AppUser&recordId=... -> { items, total, page, pageSize }, newest first.
        // ?schoolId= narrows a SuperAdmin's view to one school; an Admin sees only their own school's entries (never global
        // entries such as SuperAdmin logins) and may only pass their own school id (any other value: 403).
        api.MapGet("/audit-log", async (AuditLogService service, ClaimsPrincipal userPrincipal, int? page, int? pageSize, string? table, string? recordId, string? schoolId) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(schoolId, out var scope))
            {
                return Results.Forbid();
            }

            return Results.Ok(await service.GetAuditLogPageAsync(scope, page, pageSize, table, recordId));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("ListAuditLog")
        .WithTags("Audit log")
        .Produces<PagedResult<AuditLogEntryDto>>()
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden);
        return app;
    }
}
