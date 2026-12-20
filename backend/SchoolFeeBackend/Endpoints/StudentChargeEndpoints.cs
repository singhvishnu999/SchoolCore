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
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Student fees")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // Every route below addresses a student (and charge) by id: one of another school answers 404 like an unknown id.
        api.MapGet("/students/{id}/fee-status", async (string id, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            var scope = TenantScope.From(userPrincipal);
            var status = await service.GetFeeStatusAsync(id, scope);
            return status is not null ? Results.Ok(status) : Results.NotFound();
        })
        .WithName("GetStudentFeeStatus")
        .Produces<FeeStatusDto>()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/students/{id}/ledger", async (string id, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            var scope = TenantScope.From(userPrincipal);
            var ledger = await service.GetStudentLedgerAsync(id, scope);
            return ledger is not null ? Results.Ok(ledger) : Results.NotFound();
        })
        .WithName("GetStudentLedger")
        .Produces<StudentLedgerDto>()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/students/{id}/charges", async (string id, StudentChargeCreateRequest request, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            if (string.IsNullOrWhiteSpace(request.ChargeTypeId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["chargeTypeId"] = new[] { "chargeTypeId is required" }
                });
            }

            if (Money.Round(request.Amount) <= 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["amount"] = new[] { "amount must be greater than zero" }
                });
            }

            if (StudentChargeService.ValidateDates(request.DueDate, request.Date) is { } dateError)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [dateError.Field] = new[] { dateError.Error }
                });
            }

            var scope = TenantScope.From(userPrincipal);
            var charge = await service.AddStudentChargeAsync(id, request, scope, userPrincipal.Identity?.Name);
            return charge is not null ? Results.Created($"/api/students/{id}/charges/{charge.Id}", charge) : Results.NotFound();
        })
        .WithName("AddStudentCharge")
        // The handler returns the StudentCharge entity, whose JSON has exactly the fields of StudentChargeDto.
        .Produces<StudentChargeDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/students/{id}/charges/{chargeId}", async (string id, string chargeId, StudentChargeUpdateRequest request, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            if (Money.Round(request.Amount) <= 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["amount"] = new[] { "amount must be greater than zero" }
                });
            }

            if (StudentChargeService.ValidateDates(request.DueDate, request.Date) is { } dateError)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [dateError.Field] = new[] { dateError.Error }
                });
            }

            var scope = TenantScope.From(userPrincipal);
            var updated = await service.UpdateStudentChargeAsync(id, chargeId, request, scope, userPrincipal.Identity?.Name);
            return updated is not null ? Results.Ok(updated) : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("UpdateStudentCharge")
        .Produces<StudentChargeDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapDelete("/students/{id}/charges/{chargeId}", async (string id, string chargeId, StudentChargeService service, ClaimsPrincipal userPrincipal) =>
        {
            var scope = TenantScope.From(userPrincipal);
            var deleted = await service.DeleteStudentChargeAsync(id, chargeId, scope, userPrincipal.Identity?.Name);
            return deleted ? Results.NoContent() : Results.NotFound();
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("DeleteStudentCharge")
        .Produces(StatusCodes.Status204NoContent)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound);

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

            // schoolId: SuperAdmin picks one school (blank = every school); anyone else only their own school (else 403).
            if (!TenantScope.From(userPrincipal).TryNarrow(request.SchoolId, out var scope))
            {
                return Results.Forbid();
            }

            var result = await service.GenerateBulkMonthlyTuitionAsync(request, scope);
            return Results.Ok(result);
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("GenerateBulkMonthlyTuition")
        .Produces<BulkMonthlyTuitionResponse>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }
}
