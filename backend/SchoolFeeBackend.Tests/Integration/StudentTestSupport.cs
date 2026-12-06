using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Helpers shared by the student/import/fee test classes.</summary>
internal static class StudentTestSupport
{
    public static object TestStudentBody(
        int admissionNo,
        string classId,
        string? name = null,
        bool transportOpted = false,
        string? transportArea = null,
        string? contactNo = null,
        string? schoolId = null,
        string status = "Active") => new
    {
        admissionNo,
        name = name ?? $"Test Student {admissionNo}",
        classId,
        className = "ignored",
        transportOpted,
        transportArea,
        birthCertificateSubmitted = false,
        aadhaarSubmitted = false,
        fatherName = $"Test Father {admissionNo}",
        contactNo,
        status,
        schoolId,
    };

    public static async Task<(string Id, int AdmissionNo)> CreateTestStudentAsync(HttpClient client, string classId = "cls-nur", string? name = null, bool transportOpted = false, string? transportArea = null, string? schoolId = null)
    {
        var admissionNo = NextAdmissionNo();
        var response = await client.PostAsJsonAsync("/api/students", TestStudentBody(admissionNo, classId, name, transportOpted, transportArea, schoolId: schoolId));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return ((await ReadJsonAsync(response)).GetProperty("id").GetString()!, admissionNo);
    }

    public static async Task<string> CreateSchoolAsync(ApiFactory factory)
    {
        var response = await factory.SuperAdmin.PostAsJsonAsync("/api/schools", new
        {
            name = $"Test School {Guid.NewGuid():N}"[..24],
            academicYearStartMonth = 4,
            currentAcademicYear = "2026-27",
            status = "Active",
        });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    /// <summary>Creates a class (in the Admin's school unless a schoolId is given, then as SuperAdmin).</summary>
    public static async Task<string> CreateClassAsync(ApiFactory factory, string? schoolId = null)
    {
        var client = schoolId is null ? factory.Admin : factory.SuperAdmin;
        var response = await client.PostAsJsonAsync("/api/students/classes", new { name = $"Test Class {Guid.NewGuid():N}"[..20], sortOrder = 50, schoolId });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    public static async Task<JsonElement> CreateFeeStructureAsync(HttpClient client, string classId, decimal monthlyTuitionFee, string? schoolId = null)
    {
        var response = await client.PostAsJsonAsync("/api/fee-structures", new { classId, className = "Test Class", monthlyTuitionFee, schoolId });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return await ReadJsonAsync(response);
    }

    /// <summary>First calendar year of the seeded school's current academic year (it starts in April).</summary>
    public static async Task<int> AcademicStartYearAsync(ApiFactory factory)
    {
        var schools = await ReadJsonAsync(await factory.Admin.GetAsync("/api/schools"));
        var academicYear = schools.EnumerateArray().Single().GetProperty("currentAcademicYear").GetString()!;
        return int.Parse(academicYear[..4]);
    }

    /// <summary>A UTC instant that is the given IST wall-clock time.</summary>
    public static DateTimeOffset Ist(int year, int month, int day, int hour = 12, int minute = 0)
        => new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(5.5)).ToUniversalTime();
}
