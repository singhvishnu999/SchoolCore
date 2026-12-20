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
        var api = app.MapGroup("/api").RequireAuthorization().AddRequestValidation()
            .WithTags("Students")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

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
        })
        .WithName("ListStudents")
        .Produces<List<StudentDto>>()
        .WithMetadata(new OpenApiAlternativeResponseMetadata(StatusCodes.Status200OK, typeof(PagedResult<StudentDto>)))
        .ProducesProblem(StatusCodes.Status403Forbidden);

        // By id (read/update/delete): a student of another school answers 404 like an unknown id.
        api.MapGet("/students/{id}", async (string id, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            var student = await studentService.GetStudentAsync(id, TenantScope.From(userPrincipal));
            return student is not null ? Results.Ok(StudentDto.From(student)) : Results.NotFound();
        })
        .WithName("GetStudent")
        .Produces<StudentDto>()
        .ProducesProblem(StatusCodes.Status404NotFound);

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
        })
        .WithName("CreateStudent")
        .Produces<StudentDto>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status403Forbidden);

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
        })
        .WithName("UpdateStudent")
        .Produces<StudentDto>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapDelete("/students/{id}", async (string id, StudentService studentService, ClaimsPrincipal userPrincipal) =>
        {
            try
            {
                var deleted = await studentService.DeleteStudentAsync(id, TenantScope.From(userPrincipal), userPrincipal.Identity?.Name);
                return deleted ? Results.Ok(new MessageResponse("Student deleted successfully.")) : Results.NotFound();
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new MessageResponse(ex.Message));
            }
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("DeleteStudent")
        .Produces<MessageResponse>()
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .Produces<MessageResponse>(StatusCodes.Status409Conflict);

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
                return Results.BadRequest(new ErrorResponse("Request must be form-data with a file."));
            }

            var form = await request.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file is null)
            {
                return Results.BadRequest(new ErrorResponse("File is required."));
            }

            using var stream = file.OpenReadStream();
            var result = await importService.ImportAsync(stream, scope.SchoolId, dryRun == true, userPrincipal.Identity?.Name);
            return Results.Ok(result);
        })
        .WithName("ImportStudents")
        // Documented only: Accepts(...) would also make routing answer 415 instead of the 400 above for other content types.
        .WithMetadata(new OpenApiFormBodyMetadata(typeof(StudentImportForm)))
        .WithMetadata(new OpenApiQueryParameterMetadata("schoolId", "Target school (SuperAdmin); anyone else may only pass their own school id."))
        .Produces<ImportResult>()
        .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static IResult DateValidationProblem((string Field, string Error) error)
        => Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = new[] { error.Error } });
}
