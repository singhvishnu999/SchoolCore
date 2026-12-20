using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// POST /api/students/{id}/reminders records a sent fee reminder as an audit entry of the student (table "students",
/// field "reminder"), visible on the History tab. Open to every role of the student's own school; another school's
/// student answers 404 and nothing is written.
/// </summary>
[Collection(ApiCollection.Name)]
public class ReminderTests
{
    private readonly ApiFactory _factory;

    public ReminderTests(ApiFactory factory) => _factory = factory;

    private Task<List<AuditLogEntry>> RemindersFor(string studentId)
        => _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(a => a.TableName == "students" && a.RecordId == studentId && a.Field == "reminder")
            .OrderBy(a => a.ChangedAt)
            .ToListAsync());

    [Fact]
    public async Task Staff_can_record_a_whatsapp_reminder_with_the_balance_due_to_date()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 1234.5m, "2020-01-01");
        var balance = (await GetFeeStatusAsync(_factory.Admin, studentId)).Balance;

        var response = await _factory.Staff.PostAsJsonAsync($"/api/students/{studentId}/reminders", new { channel = "WhatsApp" });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        var body = await ReadJsonAsync(response);
        Assert.Equal(studentId, body.GetProperty("studentId").GetString());
        Assert.Equal("WhatsApp", body.GetProperty("channel").GetString());
        Assert.Equal(balance, body.GetProperty("balance").GetDecimal());
        Assert.Equal(Today(), body.GetProperty("asOf").GetString());
        Assert.Equal(ApiFactory.StaffUser, body.GetProperty("sentBy").GetString());

        var entry = Assert.Single(await RemindersFor(studentId));
        Assert.Equal(ApiFactory.SeedSchoolId, entry.SchoolId);
        Assert.Equal(ApiFactory.StaffUser, entry.ChangedBy);
        Assert.Null(entry.OldValue);
        Assert.Equal("WhatsApp", entry.NewValue);
        Assert.Equal($"Fee reminder sent via WhatsApp (balance {balance:0.00} due as of {Today()})", entry.Reason);

        // The History tab's query (Admin, table=students, recordId) returns it.
        var history = await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/audit-log?page=1&pageSize=50&table=students&recordId={studentId}"));
        Assert.Contains(history.GetProperty("items").EnumerateArray(), item => item.GetProperty("field").GetString() == "reminder");
    }

    [Fact]
    public async Task A_printed_letter_is_recorded_for_admin_and_super_admin()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);

        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/students/{studentId}/reminders", new { channel = "Letter" }), HttpStatusCode.Created);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/students/{studentId}/reminders", new { channel = "WhatsApp" }), HttpStatusCode.Created);

        var entries = await RemindersFor(studentId);
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.NewValue == "Letter" && e.ChangedBy == ApiFactory.AdminUser && e.Reason!.StartsWith("Fee reminder sent as a printed letter"));
        Assert.All(entries, e => Assert.Equal(ApiFactory.SeedSchoolId, e.SchoolId));
    }

    [Theory]
    [InlineData("SMS")]
    [InlineData("")]
    [InlineData("whatsapp")]
    public async Task Unknown_channels_are_rejected(string channel)
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        var response = await _factory.Admin.PostAsJsonAsync($"/api/students/{studentId}/reminders", new { channel });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await RemindersFor(studentId));
    }

    [Fact]
    public async Task Another_schools_student_answers_404_and_nothing_is_recorded()
    {
        var otherSchoolId = await CreateSchoolAsync(_factory);
        var otherClassId = await CreateClassAsync(_factory, otherSchoolId);
        var (otherStudentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, otherClassId, schoolId: otherSchoolId);

        foreach (var client in new[] { _factory.Admin, _factory.Staff })
        {
            var response = await client.PostAsJsonAsync($"/api/students/{otherStudentId}/reminders", new { channel = "WhatsApp" });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound,
            (await _factory.Admin.PostAsJsonAsync("/api/students/no-such-student/reminders", new { channel = "WhatsApp" })).StatusCode);
        Assert.Empty(await RemindersFor(otherStudentId));
    }

    [Fact]
    public async Task Anonymous_callers_are_refused()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        using var anonymous = _factory.CreateAnonymousClient();
        var response = await anonymous.PostAsJsonAsync($"/api/students/{studentId}/reminders", new { channel = "WhatsApp" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await RemindersFor(studentId));
    }

    [Fact]
    public async Task Defaulters_carry_the_school_and_fathers_name_for_the_reminder()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 500m, "2020-01-01");

        var defaulters = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/defaulters"));
        var row = defaulters.EnumerateArray().Single(d => d.GetProperty("studentId").GetString() == studentId);
        Assert.Equal(ApiFactory.SeedSchoolId, row.GetProperty("schoolId").GetString());
        Assert.True(row.TryGetProperty("fatherName", out var father) && father.ValueKind is JsonValueKind.String or JsonValueKind.Null);
    }
}
