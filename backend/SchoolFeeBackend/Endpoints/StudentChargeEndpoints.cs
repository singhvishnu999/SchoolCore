using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class StudentChargeEndpoints
{
    public static WebApplication MapStudentChargeEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        api.MapGet("/students/{id}/fee-status", async (string id, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var status = await service.GetFeeStatusAsync(id, schoolId);
            return status is not null ? Results.Ok(status) : Results.NotFound();
        });

        api.MapGet("/students/{id}/ledger", async (string id, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var ledger = await service.GetStudentLedgerAsync(id, schoolId);
            return ledger is not null ? Results.Ok(ledger) : Results.NotFound();
        });

        api.MapPost("/students/{id}/charges", async (string id, StudentChargeCreateRequest request, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            if (string.IsNullOrWhiteSpace(request.ChargeTypeId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["chargeTypeId"] = new[] { "chargeTypeId is required" }
                });
            }

            if (request.Amount <= 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["amount"] = new[] { "amount must be greater than zero" }
                });
            }

            if (!DateTime.TryParse(request.DueDate, out _))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["dueDate"] = new[] { "dueDate is not a valid date" }
                });
            }

            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var charge = await service.AddStudentChargeAsync(id, request, schoolId);
            return charge is not null ? Results.Created($"/api/students/{id}/charges/{charge.Id}", charge) : Results.NotFound();
        });

        api.MapPut("/students/{id}/charges/{chargeId}", async (string id, string chargeId, StudentChargeUpdateRequest request, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            if (request.Amount <= 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["amount"] = new[] { "amount must be greater than zero" }
                });
            }

            if (!DateTime.TryParse(request.DueDate, out _))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["dueDate"] = new[] { "dueDate is not a valid date" }
                });
            }

            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var updated = await service.UpdateStudentChargeAsync(id, chargeId, request, schoolId);
            return updated is not null ? Results.Ok(updated) : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapDelete("/students/{id}/charges/{chargeId}", async (string id, string chargeId, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var deleted = await service.DeleteStudentChargeAsync(id, chargeId, schoolId);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        api.MapPost("/students/bulk-monthly-tuition", async (BulkMonthlyTuitionRequest request, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            if (string.IsNullOrWhiteSpace(request.AcademicYear))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["academicYear"] = new[] { "academicYear is required" }
                });
            }

            if (request.MonthIndex < 1 || request.MonthIndex > 12)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["monthIndex"] = new[] { "monthIndex must be between 1 and 12" }
                });
            }

            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;
            if (roleClaim == "Admin" && request.SchoolId is not null && request.SchoolId != schoolClaim)
            {
                return Results.Forbid();
            }
            var effectiveSchoolId = schoolClaim ?? request.SchoolId;
            var result = await service.GenerateBulkMonthlyTuitionAsync(request, effectiveSchoolId);
            return Results.Ok(result);
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        return app;
    }
}
