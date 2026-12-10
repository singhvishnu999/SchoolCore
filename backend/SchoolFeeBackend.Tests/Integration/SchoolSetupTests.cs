using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>School academic-year settings and class maintenance (rename, duplicate names).</summary>
[Collection(ApiCollection.Name)]
public class SchoolSetupTests
{
    private readonly ApiFactory _factory;

    public SchoolSetupTests(ApiFactory factory) => _factory = factory;

    private static object SchoolBody(string currentAcademicYear, int startMonth = 4) => new
    {
        name = $"Setup School {Guid.NewGuid():N}"[..24],
        academicYearStartMonth = startMonth,
        currentAcademicYear,
        status = "Active",
    };

    [Theory]
    [InlineData("abc")]
    [InlineData("2026")]
    [InlineData("26-27")]
    [InlineData("2026-2028")]
    [InlineData("2026-28")]
    [InlineData("2026/27")]
    public async Task Malformed_academic_year_is_rejected(string academicYear)
    {
        var create = await _factory.SuperAdmin.PostAsJsonAsync("/api/schools", SchoolBody(academicYear));
        await AssertStatusAsync(create, HttpStatusCode.BadRequest);

        var schoolId = await CreateSchoolAsync(_factory);
        var update = await _factory.SuperAdmin.PutAsJsonAsync($"/api/schools/{schoolId}", SchoolBody(academicYear));
        await AssertStatusAsync(update, HttpStatusCode.BadRequest);
        Assert.Equal("2026-27", await _factory.WithDbAsync(db => db.Schools.Where(s => s.Id == schoolId).Select(s => s.CurrentAcademicYear).SingleAsync()));
    }

    [Theory]
    [InlineData("2026-27", "2026-27")]
    [InlineData("2026-2027", "2026-2027")]
    [InlineData(" 2099-00 ", "2099-00")]
    public async Task Well_formed_academic_year_is_accepted_and_trimmed(string academicYear, string stored)
    {
        var create = await _factory.SuperAdmin.PostAsJsonAsync("/api/schools", SchoolBody(academicYear));
        await AssertStatusAsync(create, HttpStatusCode.Created);
        Assert.Equal(stored, (await ReadJsonAsync(create)).GetProperty("currentAcademicYear").GetString());
    }

    [Fact]
    public async Task Renaming_a_class_renames_it_on_its_students_fee_structures_and_rules()
    {
        var classId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, classId, 450);
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin, classId);
        var newName = $"Renamed {Guid.NewGuid():N}"[..20];

        var response = await _factory.Admin.PutAsJsonAsync($"/api/students/classes/{classId}", new { name = newName, sortOrder = 7 });
        await AssertStatusAsync(response, HttpStatusCode.OK);

        var student = await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/students/{studentId}"));
        Assert.Equal(newName, student.GetProperty("className").GetString());
        Assert.Equal(newName, await _factory.WithDbAsync(db => db.FeeStructures.Where(f => f.ClassId == classId).Select(f => f.ClassName).SingleAsync()));
    }

    [Fact]
    public async Task Class_names_are_unique_within_a_school()
    {
        var name = $"Unique {Guid.NewGuid():N}"[..20];
        var first = await _factory.Admin.PostAsJsonAsync("/api/students/classes", new { name, sortOrder = 60 });
        await AssertStatusAsync(first, HttpStatusCode.Created);

        var duplicate = await _factory.Admin.PostAsJsonAsync("/api/students/classes", new { name = $" {name.ToUpperInvariant()} ", sortOrder = 61 });
        await AssertStatusAsync(duplicate, HttpStatusCode.Conflict);

        var otherId = await CreateClassAsync(_factory);
        var rename = await _factory.Admin.PutAsJsonAsync($"/api/students/classes/{otherId}", new { name, sortOrder = 62 });
        await AssertStatusAsync(rename, HttpStatusCode.Conflict);

        // A class may keep (or re-case) its own name, and another school may use the same name.
        var firstId = (await ReadJsonAsync(first)).GetProperty("id").GetString()!;
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/classes/{firstId}", new { name = name.ToLowerInvariant(), sortOrder = 63 }), HttpStatusCode.OK);
        var otherSchoolId = await CreateSchoolAsync(_factory);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync("/api/students/classes", new { name, sortOrder = 1, schoolId = otherSchoolId }), HttpStatusCode.Created);
    }
}
