using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Students.Dob / AdmissionDate are PostgreSQL dates. The API keeps "yyyy-MM-dd" strings, validates them strictly (400
/// under the field's name) and rejects a date of birth in the future; the import reads the usual spreadsheet formats and
/// real Excel date cells, and reports anything else as a row error. Also: the History tab's audit query per student.
/// </summary>
[Collection(ApiCollection.Name)]
public class StudentDateTests
{
    private readonly ApiFactory _factory;

    public StudentDateTests(ApiFactory factory) => _factory = factory;

    private static object Body(int admissionNo, string? dob, string? admissionDate, string? fatherName = null, string? motherName = null, string? name = null) => new
    {
        admissionNo,
        name = name ?? $"Date Student {admissionNo}",
        classId = "cls-nur",
        className = "Nursery",
        transportOpted = false,
        birthCertificateSubmitted = false,
        aadhaarSubmitted = false,
        fatherName = fatherName ?? $"Date Father {admissionNo}",
        motherName,
        dob,
        admissionDate,
        status = "Active",
    };

    private Task<SchoolFeeBackend.Entities.Student> StoredAsync(string id)
        => _factory.WithDbAsync(db => db.Students.AsNoTracking().SingleAsync(s => s.Id == id));

    [Fact]
    public async Task Dates_round_trip_as_yyyy_MM_dd_and_are_stored_as_dates()
    {
        var create = await _factory.Admin.PostAsJsonAsync("/api/students", Body(NextAdmissionNo(), "2015-03-04", "2026-06-01"));
        await AssertStatusAsync(create, HttpStatusCode.Created);
        var text = await create.Content.ReadAsStringAsync();
        Assert.Contains("\"dob\":\"2015-03-04\"", text);
        Assert.Contains("\"admissionDate\":\"2026-06-01\"", text);
        var id = (await ReadJsonAsync(create)).GetProperty("id").GetString()!;

        var stored = await StoredAsync(id);
        Assert.Equal(new DateOnly(2015, 3, 4), stored.Dob);
        Assert.Equal(new DateOnly(2026, 6, 1), stored.AdmissionDate);

        var get = await (await _factory.Admin.GetAsync($"/api/students/{id}")).Content.ReadAsStringAsync();
        Assert.Contains("\"dob\":\"2015-03-04\"", get);

        // Blank clears; the audit entry carries yyyy-MM-dd text.
        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{id}", Body(stored.AdmissionNo, "2015-03-05", ""));
        await AssertStatusAsync(update, HttpStatusCode.OK);
        Assert.Contains("\"admissionDate\":null", await update.Content.ReadAsStringAsync());
        stored = await StoredAsync(id);
        Assert.Equal(new DateOnly(2015, 3, 5), stored.Dob);
        Assert.Null(stored.AdmissionDate);
        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries.SingleAsync(a => a.RecordId == id && a.Field == "dob"));
        Assert.Equal(("2015-03-04", "2015-03-05"), (audit.OldValue, audit.NewValue));
    }

    [Theory]
    [InlineData("dob", "04/03/2015")]
    [InlineData("dob", "2015-02-30")]
    [InlineData("dob", "2015-03-04T00:00:00")]
    [InlineData("dob", "yesterday")]
    [InlineData("dob", "0215-03-04")]
    [InlineData("admissionDate", "01-06-2026")]
    [InlineData("admissionDate", "2026-13-01")]
    public async Task Invalid_dates_are_a_400_on_create_and_update(string field, string value)
    {
        var admissionNo = NextAdmissionNo();
        var body = field == "dob" ? Body(admissionNo, value, null) : Body(admissionNo, null, value);
        var create = await _factory.Admin.PostAsJsonAsync("/api/students", body);
        await AssertStatusAsync(create, HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(create)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), errors.ToString());
        Assert.False(await _factory.WithDbAsync(db => db.Students.AnyAsync(s => s.SchoolId == ApiFactory.SeedSchoolId && s.AdmissionNo == admissionNo)));

        var (id, number) = await CreateTestStudentAsync(_factory.Admin);
        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{id}", field == "dob" ? Body(number, value, null) : Body(number, null, value));
        await AssertStatusAsync(update, HttpStatusCode.BadRequest);
        Assert.True((await ReadJsonAsync(update)).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Date_of_birth_cannot_be_in_the_future_in_IST()
    {
        // 23:30 IST on 9 Jan 2027 is still 9 Jan in India (but 18:00 UTC).
        using var frozen = _factory.FreezeClock(Ist(2027, 1, 9, 23, 30));

        var future = await _factory.Admin.PostAsJsonAsync("/api/students", Body(NextAdmissionNo(), "2027-01-10", null));
        await AssertStatusAsync(future, HttpStatusCode.BadRequest);
        Assert.Contains("future", (await ReadJsonAsync(future)).GetProperty("errors").GetProperty("dob")[0].GetString());

        var today = await _factory.Admin.PostAsJsonAsync("/api/students", Body(NextAdmissionNo(), "2027-01-09", "2027-04-01"));
        await AssertStatusAsync(today, HttpStatusCode.Created); // an admission date in the future is fine
    }

    [Fact]
    public async Task Duplicate_detection_still_works_and_logs_the_attempt()
    {
        var father = $"Dup Father {Guid.NewGuid():N}"[..20];
        var first = await _factory.Admin.PostAsJsonAsync("/api/students", Body(NextAdmissionNo(), "2016-01-02", null, father, "Dup Mother", "Dup Child"));
        await AssertStatusAsync(first, HttpStatusCode.Created);
        var logsBefore = await _factory.WithDbAsync(db => db.StudentDuplicateLogs.CountAsync());

        var again = await _factory.Admin.PostAsJsonAsync("/api/students", Body(NextAdmissionNo(), "2016-01-02", null, father, "Dup Mother", "Dup Child"));
        await AssertStatusAsync(again, HttpStatusCode.BadRequest);
        Assert.Contains("identity already exists", await again.Content.ReadAsStringAsync());
        Assert.Equal(logsBefore + 1, await _factory.WithDbAsync(db => db.StudentDuplicateLogs.CountAsync()));
    }

    // ---------------------------------------------------------------- import

    private async Task<JsonElement> ImportAsync(IEnumerable<string[]> rows, bool dryRun)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(XlsxBuilder.Build(new[] { "Admission No", "Student Name", "Class", "Date of Birth" }, rows));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "students.xlsx");
        var response = await _factory.Admin.PostAsync($"/api/students/import?dryRun={dryRun.ToString().ToLowerInvariant()}", content);
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    private static List<string> Errors(JsonElement result) => result.GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToList();

    [Fact]
    public async Task Import_reads_common_formats_and_real_Excel_date_cells()
    {
        var cases = new (string Cell, DateOnly? Expected)[]
        {
            ("2015-03-04", new DateOnly(2015, 3, 4)),
            ("2015-03-04 00:00:00", new DateOnly(2015, 3, 4)),
            ("2015/03/04", new DateOnly(2015, 3, 4)),
            ("04-03-2015", new DateOnly(2015, 3, 4)),
            ("04/03/2015", new DateOnly(2015, 3, 4)),
            ("4.3.2015", new DateOnly(2015, 3, 4)),
            ("28|02|2016", new DateOnly(2016, 2, 28)),
            ("29/02/2016", new DateOnly(2016, 2, 29)),
            (XlsxBuilder.Date(new DateOnly(2014, 12, 31)), new DateOnly(2014, 12, 31)),
            ("", null),
        };
        var numbers = cases.Select(_ => NextAdmissionNo()).ToList();
        var rows = cases.Select((c, i) => new[] { numbers[i].ToString(), $"Dated Import {numbers[i]}", "Nursery", c.Cell }).ToList();

        var result = await ImportAsync(rows, dryRun: false);
        Assert.Empty(Errors(result));
        Assert.Equal(cases.Length, result.GetProperty("importedCount").GetInt32());

        var stored = await _factory.WithDbAsync(db => db.Students.AsNoTracking()
            .Where(s => s.SchoolId == ApiFactory.SeedSchoolId && numbers.Contains(s.AdmissionNo))
            .ToDictionaryAsync(s => s.AdmissionNo, s => s.Dob));
        for (var i = 0; i < cases.Length; i++)
        {
            Assert.Equal(cases[i].Expected, stored[numbers[i]]);
        }
    }

    [Fact]
    public async Task Import_reports_unreadable_and_future_dates_as_row_errors()
    {
        using var frozen = _factory.FreezeClock(Ist(2027, 1, 9));
        var rows = new[]
        {
            new[] { NextAdmissionNo().ToString(), "Bad Date One", "Nursery", "31/09/2021" },      // no such day
            new[] { NextAdmissionNo().ToString(), "Bad Date Two", "Nursery", "13/13/2015" },      // no such month
            new[] { NextAdmissionNo().ToString(), "Bad Date Three", "Nursery", "03|12|0222" },    // year typo
            new[] { NextAdmissionNo().ToString(), "Bad Date Four", "Nursery", "March 4th" },
            new[] { NextAdmissionNo().ToString(), "Bad Date Five", "Nursery", "#num:42068" },     // a number, not a date cell
            new[] { NextAdmissionNo().ToString(), "Bad Date Six", "Nursery", "10/01/2027" },      // tomorrow
            new[] { NextAdmissionNo().ToString(), "Good Date", "Nursery", "09/01/2027" },         // today
        };

        var dry = await ImportAsync(rows, dryRun: true);
        Assert.Equal(1, dry.GetProperty("importedCount").GetInt32());
        Assert.Equal(6, dry.GetProperty("failedCount").GetInt32());
        var errors = Errors(dry);
        Assert.Contains(errors, e => e.StartsWith("Row 2:") && e.Contains("31/09/2021") && e.Contains("not a valid date"));
        Assert.Contains(errors, e => e.StartsWith("Row 3:") && e.Contains("13/13/2015"));
        Assert.Contains(errors, e => e.StartsWith("Row 4:") && e.Contains("0222"));
        Assert.Contains(errors, e => e.StartsWith("Row 5:") && e.Contains("March 4th"));
        Assert.Contains(errors, e => e.StartsWith("Row 6:") && e.Contains("42068"));
        Assert.Contains(errors, e => e.StartsWith("Row 7:") && e.Contains("future"));

        var real = await ImportAsync(rows, dryRun: false);
        Assert.Equal(0, real.GetProperty("importedCount").GetInt32());
    }

    // ---------------------------------------------------------------- History tab (audit per student)

    private async Task<JsonElement> HistoryAsync(HttpClient client, string studentId)
    {
        var response = await client.GetAsync($"/api/audit-log?table=students&recordId={studentId}&page=1&pageSize=20");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    [Fact]
    public async Task Student_history_is_filtered_per_student_and_tenant_safe()
    {
        var (id, number) = await CreateTestStudentAsync(_factory.Admin);
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{id}", Body(number, "2017-07-07", null, $"Test Father {number}", name: $"Test Student {number}")), HttpStatusCode.OK);

        var history = await HistoryAsync(_factory.Admin, id);
        var items = history.GetProperty("items").EnumerateArray().ToList();
        Assert.All(items, i => Assert.Equal(id, i.GetProperty("recordId").GetString()));
        Assert.Contains(items, i => i.GetProperty("field").GetString() == "dob" && i.GetProperty("newValue").GetString() == "2017-07-07");
        Assert.Contains(items, i => i.GetProperty("reason").GetString()!.StartsWith("Student created"));

        // Another school's student: its entries are invisible to this Admin (no 403/404 that would reveal it exists).
        var otherSchool = await CreateSchoolAsync(_factory);
        var otherClass = await CreateClassAsync(_factory, otherSchool);
        var (otherId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, otherClass, schoolId: otherSchool);
        Assert.Equal(0, (await HistoryAsync(_factory.Admin, otherId)).GetProperty("total").GetInt32());
        Assert.True((await HistoryAsync(_factory.SuperAdmin, otherId)).GetProperty("total").GetInt32() > 0);

        // Staff never sees the audit log.
        var staff = await _factory.Staff.GetAsync($"/api/audit-log?table=students&recordId={id}");
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
    }
}
