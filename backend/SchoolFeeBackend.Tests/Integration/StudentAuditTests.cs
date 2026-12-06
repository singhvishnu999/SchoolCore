using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class StudentAuditTests
{
    private readonly ApiFactory _factory;

    public StudentAuditTests(ApiFactory factory) => _factory = factory;

    private Task<List<AuditLogEntry>> AuditFor(string studentId)
        => _factory.WithDbAsync(db => db.AuditLogEntries.Where(a => a.TableName == "students" && a.RecordId == studentId).OrderBy(a => a.ChangedAt).ToListAsync());

    [Fact]
    public async Task Create_update_and_delete_are_audited_with_the_acting_user()
    {
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Staff);

        var created = Assert.Single(await AuditFor(studentId));
        Assert.Equal(ApiFactory.StaffUser, created.ChangedBy);
        Assert.Equal(ApiFactory.SeedSchoolId, created.SchoolId);
        Assert.Null(created.OldValue);
        Assert.Contains(admissionNo.ToString(), created.NewValue);
        Assert.StartsWith("Student created", created.Reason);

        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}",
            TestStudentBody(admissionNo, "cls-lkg", name: "Renamed Student", contactNo: "9876543210"));
        await AssertStatusAsync(update, HttpStatusCode.OK);

        var changes = (await AuditFor(studentId)).Where(a => a.Reason == "Student updated").ToDictionary(a => a.Field!);
        Assert.Equal(new[] { "class", "contact_no", "name" }, changes.Keys.OrderBy(k => k));
        Assert.Equal(("Nursery", "LKG"), (changes["class"].OldValue, changes["class"].NewValue));
        Assert.Equal(($"Test Student {admissionNo}", "Renamed Student"), (changes["name"].OldValue, changes["name"].NewValue));
        Assert.Equal((null, "9876543210"), (changes["contact_no"].OldValue, changes["contact_no"].NewValue));
        Assert.All(changes.Values, a => Assert.Equal(ApiFactory.AdminUser, a.ChangedBy));

        // Saving without changes adds no field entries.
        var before = (await AuditFor(studentId)).Count;
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}",
            TestStudentBody(admissionNo, "cls-lkg", name: "Renamed Student", contactNo: "9876543210")), HttpStatusCode.OK);
        Assert.Equal(before, (await AuditFor(studentId)).Count);

        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/students/{studentId}"), HttpStatusCode.OK);
        var deleted = (await AuditFor(studentId)).Single(a => a.Reason!.StartsWith("Student deleted"));
        Assert.Equal(ApiFactory.AdminUser, deleted.ChangedBy);
        Assert.Contains("Renamed Student", deleted.OldValue);
        Assert.Null(deleted.NewValue);
    }

    [Fact]
    public async Task Rejected_changes_are_not_audited()
    {
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin);
        var bad = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, "cls-does-not-exist", name: "Should Not Stick"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Single(await AuditFor(studentId));
    }
}
