using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Infrastructure;

namespace SchoolFeeBackend.Endpoints;

/// <summary>
/// Accountant reports. Each covers exactly one school: Admin/Staff always their own (any other schoolId: 403); a SuperAdmin
/// must pick one with ?schoolId= (missing: 400, unknown: 404). Dates are yyyy-MM-dd business dates (IST) and default to
/// today. Access: Staff may run the daily collection (cash tally) and the defaulter list (they already see defaulters);
/// the collection summary, class-wise dues and concessions are for Admin and SuperAdmin.
/// </summary>
public static class ReportEndpoints
{
    public static WebApplication MapReportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/reports").RequireAuthorization().AddRequestValidation()
            .WithTags("Reports")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/daily-collection", async (string? schoolId, string? from, string? to, ReportService service, ClaimsPrincipal userPrincipal) =>
        {
            var (error, scope, school) = await ResolveSchoolAsync(schoolId, userPrincipal, service);
            if (error is not null) return error;
            if (!TryParseRange(from, to, service.Today, ReportService.MaxDailyCollectionDays, out var range, out error)) return error;
            return Results.Ok(await service.GetDailyCollectionAsync(scope, school!, range.From, range.To));
        })
        .WithName("GetDailyCollectionReport")
        .Produces<DailyCollectionReportDto>();

        // ?academicYear= ("2026-27") covers that whole year from the school's start month and overrides from/to.
        api.MapGet("/collection-summary", async (string? schoolId, string? from, string? to, string? academicYear, ReportService service, ClaimsPrincipal userPrincipal) =>
        {
            var (error, scope, school) = await ResolveSchoolAsync(schoolId, userPrincipal, service);
            if (error is not null) return error;
            (DateOnly From, DateOnly To) range;
            if (!string.IsNullOrWhiteSpace(academicYear))
            {
                var yearRange = await service.AcademicYearRangeAsync(school!.Id, academicYear);
                if (yearRange is null) return Invalid("academicYear", "Academic year must look like 2026-27.");
                range = yearRange.Value;
            }
            else if (!TryParseRange(from, to, service.Today, ReportService.MaxRangeDays, out range, out error))
            {
                return error;
            }

            return Results.Ok(await service.GetCollectionSummaryAsync(scope, school!, range.From, range.To, string.IsNullOrWhiteSpace(academicYear) ? null : academicYear.Trim()));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("GetCollectionSummaryReport")
        .Produces<CollectionSummaryReportDto>();

        api.MapGet("/class-dues", async (string? schoolId, string? asOf, ReportService service, ClaimsPrincipal userPrincipal) =>
        {
            var (error, scope, school) = await ResolveSchoolAsync(schoolId, userPrincipal, service);
            if (error is not null) return error;
            if (!TryParseDate(asOf, "asOf", service.Today, out var date, out error)) return error;
            return Results.Ok(await service.GetClassDuesAsync(scope, school!, date));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("GetClassDuesReport")
        .Produces<ClassDuesReportDto>();

        // Also the class-wise dues drill-down (?classId=). A class of another school answers 404 like an unknown one.
        api.MapGet("/defaulters", async (string? schoolId, string? asOf, string? classId, ReportService service, ClaimsPrincipal userPrincipal) =>
        {
            var (error, scope, school) = await ResolveSchoolAsync(schoolId, userPrincipal, service);
            if (error is not null) return error;
            if (!TryParseDate(asOf, "asOf", service.Today, out var date, out error)) return error;
            string? className = null;
            var trimmedClassId = string.IsNullOrWhiteSpace(classId) ? null : classId.Trim();
            if (trimmedClassId is not null)
            {
                className = await service.FindClassNameAsync(scope, trimmedClassId);
                if (className is null) return Results.NotFound();
            }

            return Results.Ok(await service.GetDefaultersAsync(scope, school!, date, trimmedClassId, className));
        })
        .WithName("GetDefaulterReport")
        .Produces<DefaulterReportDto>();

        api.MapGet("/concessions", async (string? schoolId, string? from, string? to, ReportService service, ClaimsPrincipal userPrincipal) =>
        {
            var (error, scope, school) = await ResolveSchoolAsync(schoolId, userPrincipal, service);
            if (error is not null) return error;
            if (!TryParseRange(from, to, service.Today, ReportService.MaxRangeDays, out var range, out error)) return error;
            return Results.Ok(await service.GetConcessionsAsync(scope, school!, range.From, range.To));
        })
        .RequireAuthorization("RequireAdminOrSuperAdmin")
        .WithName("GetConcessionReport")
        .Produces<ConcessionReportDto>();

        return app;
    }

    private static async Task<(IResult? Error, TenantScope Scope, ReportSchoolDto? School)> ResolveSchoolAsync(string? schoolId, ClaimsPrincipal userPrincipal, ReportService service)
    {
        if (!TenantScope.From(userPrincipal).TryNarrow(schoolId, out var scope)) return (Results.Forbid(), scope, null);
        if (scope.SchoolId is null) return (Invalid("schoolId", "Choose a school for the report."), scope, null);
        var school = await service.GetSchoolAsync(scope);
        return school is null ? (Results.NotFound(), scope, null) : (null, scope, school);
    }

    private static IResult Invalid(string field, string message)
        => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = new[] { message } });

    private static bool TryParseDate(string? value, string field, DateOnly fallback, out DateOnly date, out IResult? error)
    {
        error = null;
        date = fallback;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (IsoDate.TryParse(value, out date)) return true;
        error = Invalid(field, "Dates must be yyyy-MM-dd.");
        return false;
    }

    /// <summary>from (default today) and to (default from), from &lt;= to, at most <paramref name="maxDays"/> days inclusive.</summary>
    private static bool TryParseRange(string? from, string? to, DateOnly today, int maxDays, out (DateOnly From, DateOnly To) range, out IResult? error)
    {
        range = (today, today);
        if (!TryParseDate(from, "from", today, out var start, out error)) return false;
        if (!TryParseDate(to, "to", start, out var end, out error)) return false;
        if (end < start)
        {
            error = Invalid("to", "The end date must not be before the start date.");
            return false;
        }

        if (end.DayNumber - start.DayNumber + 1 > maxDays)
        {
            error = Invalid("to", $"Choose a range of at most {maxDays} days.");
            return false;
        }

        range = (start, end);
        return true;
    }
}
