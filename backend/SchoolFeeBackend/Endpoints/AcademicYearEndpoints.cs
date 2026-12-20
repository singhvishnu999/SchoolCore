using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

/// <summary>
/// "Start new academic year" (see <see cref="AcademicYearRolloverService"/>). Admin: own school only (any other schoolId:
/// 403). SuperAdmin: any school, named by schoolId (required). Staff: 403.
/// </summary>
public static class AcademicYearEndpoints
{
    public static WebApplication MapAcademicYearEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/academic-year").RequireAuthorization().AddRequestValidation()
            .RequireAuthorization("RequireAdminOrSuperAdmin")
            .WithTags("Academic year")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        api.MapGet("/rollover/preview", async (string? schoolId, AcademicYearRolloverService service, ClaimsPrincipal userPrincipal) =>
        {
            if (ResolveSchool(userPrincipal, schoolId) is not { } target) return Results.Forbid();
            if (target.SchoolId is null) return SchoolIdRequired();
            try
            {
                var preview = await service.PreviewAsync(target.SchoolId, target.Scope);
                return preview is not null ? Results.Ok(preview) : Results.NotFound();
            }
            catch (ValidationException ex)
            {
                return General(ex.Message);
            }
        })
        .WithName("PreviewAcademicYearRollover")
        .Produces<RolloverPreviewDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/rollover", async (RolloverExecuteRequest request, AcademicYearRolloverService service, ClaimsPrincipal userPrincipal) =>
        {
            if (ResolveSchool(userPrincipal, request.SchoolId) is not { } target) return Results.Forbid();
            if (target.SchoolId is null) return SchoolIdRequired();
            try
            {
                var result = await service.ExecuteAsync(target.SchoolId, request, target.Scope);
                return result is not null ? Results.Ok(result) : Results.NotFound();
            }
            catch (ValidationException ex)
            {
                return General(ex.Message);
            }
            catch (RolloverConflictException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .WithName("RunAcademicYearRollover")
        .Produces<RolloverSummaryDto>()
        .Produces<MessageResponse>(StatusCodes.Status409Conflict)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/rollovers", async (string? schoolId, AcademicYearRolloverService service, ClaimsPrincipal userPrincipal) =>
        {
            if (ResolveSchool(userPrincipal, schoolId) is not { } target) return Results.Forbid();
            if (target.SchoolId is null) return SchoolIdRequired();
            var history = await service.HistoryAsync(target.SchoolId, target.Scope);
            return history is not null ? Results.Ok(history) : Results.NotFound();
        })
        .WithName("ListAcademicYearRollovers")
        .Produces<List<RolloverSummaryDto>>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    /// <summary>
    /// The school the request is about: an Admin's own school (a different explicit schoolId: null, answered 403); for a
    /// SuperAdmin the explicit schoolId (SchoolId null when missing, answered 400).
    /// </summary>
    private static (TenantScope Scope, string? SchoolId)? ResolveSchool(ClaimsPrincipal principal, string? requestedSchoolId)
    {
        if (!TenantScope.From(principal).TryNarrow(requestedSchoolId, out var scope)) return null;
        return (scope, scope.SchoolId);
    }

    private static IResult SchoolIdRequired()
        => Results.ValidationProblem(new Dictionary<string, string[]> { ["schoolId"] = new[] { "schoolId is required: choose a school." } });

    private static IResult General(string message)
        => Results.ValidationProblem(new Dictionary<string, string[]> { ["general"] = new[] { message } });
}
