using System.Net;
using System.Net.Http.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>The "start new academic year" responses against their OpenAPI schemas (on a throwaway school, never the seeded one).</summary>
public partial class OpenApiContractTests
{
    [Fact]
    public async Task Academic_year_rollover_responses_match_their_documented_schemas()
    {
        var document = await GetDocumentAsync();
        var superAdmin = _factory.SuperAdmin;
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var schoolId = await CreateSchoolAsync(_factory);
        var classResponse = await superAdmin.PostAsJsonAsync("/api/students/classes", new { name = "Class 1", sortOrder = 1, schoolId });
        await AssertStatusAsync(classResponse, HttpStatusCode.Created);
        var classId = (await ReadJsonAsync(classResponse)).GetProperty("id").GetString()!;
        await CreateFeeStructureAsync(superAdmin, classId, 300, schoolId);
        await CreateTestStudentAsync(superAdmin, classId, schoolId: schoolId);

        var preview = await superAdmin.GetAsync($"/api/academic-year/rollover/preview?schoolId={schoolId}");
        await AssertStatusAsync(preview, HttpStatusCode.OK);
        AssertMatches(document, "/api/academic-year/rollover/preview", "get", "200", await ReadJsonAsync(preview));

        var body = new
        {
            schoolId,
            expectedCurrentAcademicYear = "2026-27",
            targetAcademicYear = "2027-28",
            classMappings = new[] { new { fromClassId = classId, toClassId = (string?)null } },
            copyChargeRules = true,
        };
        var run = await superAdmin.PostAsJsonAsync("/api/academic-year/rollover", body);
        await AssertStatusAsync(run, HttpStatusCode.OK);
        AssertMatches(document, "/api/academic-year/rollover", "post", "200", await ReadJsonAsync(run));

        var again = await superAdmin.PostAsJsonAsync("/api/academic-year/rollover", body);
        await AssertStatusAsync(again, HttpStatusCode.Conflict);
        AssertMatches(document, "/api/academic-year/rollover", "post", "409", await ReadJsonAsync(again));

        var history = await superAdmin.GetAsync($"/api/academic-year/rollovers?schoolId={schoolId}");
        await AssertStatusAsync(history, HttpStatusCode.OK);
        AssertMatches(document, "/api/academic-year/rollovers", "get", "200", await ReadJsonAsync(history));

        // After the rollover: the next year, no students left.
        var afterwards = await superAdmin.GetAsync($"/api/academic-year/rollover/preview?schoolId={schoolId}");
        await AssertStatusAsync(afterwards, HttpStatusCode.OK);
        AssertMatches(document, "/api/academic-year/rollover/preview", "get", "200", await ReadJsonAsync(afterwards));
    }
}
