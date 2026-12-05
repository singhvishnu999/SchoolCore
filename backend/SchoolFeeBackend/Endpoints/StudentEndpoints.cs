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

        api.MapGet("/students", async (string? classId, string? status, string? search, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            return await studentService.GetStudentsAsync(classId, status, search, schoolId);
        });

        api.MapGet("/students/{id}", async (string id, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            var student = await studentService.GetStudentAsync(id, schoolId);
            return student is not null ? Results.Ok(student) : Results.NotFound();
        });

        api.MapPost("/students", async (StudentCreateRequest request, StudentService studentService, ClaimsPrincipal userPrincipal) =>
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

            try
            {
                var student = await studentService.CreateStudentAsync(effectiveSchoolId, request);
                return Results.Created($"/api/students/{student.Id}", student);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { errors = new { student = new[] { ex.Message } } });
            }
        });

        api.MapPut("/students/{id}", async (string id, StudentUpdateRequest request, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            try
            {
                var student = await studentService.UpdateStudentAsync(id, schoolId, request);
                return student is not null ? Results.Ok(student) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { errors = new { student = new[] { ex.Message } } });
            }
        });

        api.MapDelete("/students/{id}", async (string id, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            if (roleClaim != "Admin" && roleClaim != "SuperAdmin")
            {
                return Results.Forbid();
            }

            var schoolId = userPrincipal.FindFirst("schoolId")?.Value;
            try
            {
                var deleted = await studentService.DeleteStudentAsync(id, schoolId);
                return deleted ? Results.Ok(new { message = "Student deleted successfully." }) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { message = ex.Message });
            }
        });

        api.MapPost("/students/import", async (HttpRequest request, StudentImportService importService, ClaimsPrincipal userPrincipal) =>
        {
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

            var roleClaim = userPrincipal.FindFirst(ClaimTypes.Role)?.Value;
            var schoolClaim = userPrincipal.FindFirst("schoolId")?.Value;

            string? targetSchoolId = null;
            if (roleClaim == "SuperAdmin")
            {
                targetSchoolId = request.Query["schoolId"].FirstOrDefault();
            }
            else
            {
                targetSchoolId = schoolClaim;
            }

            using var stream = file.OpenReadStream();
            var result = await importService.ImportAsync(stream, targetSchoolId);
            return Results.Ok(result);
        });

        return app;
    }
}
