using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

public static class StudentEndpoints
{
    public static WebApplication MapStudentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation();

        // Without `page` the response is the plain array (backwards compatible); with `page` it is
        // { items, total, page, pageSize }. `schoolId` narrows a SuperAdmin's list to one school; anyone else always gets
        // their own school and may only pass their own school id (any other value: 403).
        api.MapGet("/students", async (string? classId, string? status, string? search, string? schoolId, int? page, int? pageSize, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(schoolId, out var scope))
            {
                return Results.Forbid();
            }

            if (page is null)
            {
                return Results.Ok(await studentService.GetStudentsAsync(classId, status, search, scope));
            }

            return Results.Ok(await studentService.GetStudentsPageAsync(classId, status, search, scope, page, pageSize));
        });

        // By id (read/update/delete): a student of another school answers 404 like an unknown id.
        api.MapGet("/students/{id}", async (string id, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            var student = await studentService.GetStudentAsync(id, TenantScope.From(userPrincipal));
            return student is not null ? Results.Ok(StudentDto.From(student)) : Results.NotFound();
        });

        // schoolId in the body: SuperAdmin picks the school; anyone else may only name their own school (else 403).
        // A class of another school is rejected exactly like an unknown class (400).
        api.MapPost("/students", async (StudentCreateRequest request, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(request.SchoolId, out var scope))
            {
                return Results.Forbid();
            }

            if (scope.SchoolId is null)
            {
                return Results.BadRequest(new { errors = new { schoolId = new[] { "SchoolId is required" } } });
            }

            if (studentService.ValidateDates(request.Dob, request.AdmissionDate) is { } dateError)
            {
                return DateValidationProblem(dateError);
            }

            try
            {
                var student = await studentService.CreateStudentAsync(scope, request, userPrincipal.Identity?.Name);
                return Results.Created($"/api/students/{student.Id}", StudentDto.From(student));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { errors = new { student = new[] { ex.Message } } });
            }
        });

        // dob / admissionDate: blank or yyyy-MM-dd (else 400 under that field); a date of birth after today is a 400 too.
        api.MapPut("/students/{id}", async (string id, StudentUpdateRequest request, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            if (studentService.ValidateDates(request.Dob, request.AdmissionDate) is { } dateError)
            {
                return DateValidationProblem(dateError);
            }

            try
            {
                var student = await studentService.UpdateStudentAsync(id, TenantScope.From(userPrincipal), request, userPrincipal.Identity?.Name);
                return student is not null ? Results.Ok(StudentDto.From(student)) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { errors = new { student = new[] { ex.Message } } });
            }
        });

        api.MapDelete("/students/{id}", async (string id, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var deleted = await studentService.DeleteStudentAsync(id, TenantScope.From(userPrincipal), userPrincipal.Identity?.Name);
                return deleted ? Results.Ok(new { message = "Student deleted successfully." }) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { message = ex.Message });
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin");

        // ?dryRun=true validates every row and saves nothing; otherwise the import is all-or-nothing (see StudentImportService).
        // ?schoolId= picks the target school for a SuperAdmin; anyone else imports into their own school and may only
        // pass their own school id (any other value: 403).
        api.MapPost("/students/import", async (HttpRequest request, bool? dryRun, StudentImportService importService, ClaimsPrincipal userPrincipal) =>
        {
            if (!TenantScope.From(userPrincipal).TryNarrow(request.Query["schoolId"].FirstOrDefault(), out var scope))
            {
                return Results.Forbid();
            }

            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "Request must be form-data with a file." });
            }

            var form = await request.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file is null)
            {
                return Results.BadRequest(new { error = "File is required." });
            }

            using var stream = file.OpenReadStream();
            var result = await importService.ImportAsync(stream, scope.SchoolId, dryRun == true, userPrincipal.Identity?.Name);
            return Results.Ok(result);
        });

        return app;
    }

    private static IResult DateValidationProblem((string Field, string Error) error)
        => Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = new[] { error.Error } });
}
