using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Import row validation: status values, transport columns/areas, field limits and row numbers.</summary>
[Collection(ApiCollection.Name)]
public class ImportValidationTests
{
    private readonly ApiFactory _factory;

    public ImportValidationTests(ApiFactory factory) => _factory = factory;

    private async Task<JsonElement> ImportAsync(string[] headers, IEnumerable<string[]> rows, bool dryRun = false)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(XlsxBuilder.Build(headers, rows));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "students.xlsx");
        var response = await _factory.Admin.PostAsync($"/api/students/import?dryRun={dryRun.ToString().ToLowerInvariant()}", content);
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    private static List<string> Errors(JsonElement result) => result.GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToList();

    private async Task<string> CreateTransportAreaAsync(decimal monthlyFee)
    {
        var area = $"Import Route {Guid.NewGuid():N}"[..22];
        var response = await _factory.Admin.PostAsJsonAsync("/api/transport-fees", new { area, monthlyFee });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return area;
    }

    private Task<SchoolFeeBackend.Entities.Student?> StudentAsync(int admissionNo)
        => _factory.WithDbAsync(db => db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.SchoolId == ApiFactory.SeedSchoolId && s.AdmissionNo == admissionNo));

    [Fact]
    public async Task Status_is_stored_in_its_canonical_form_and_unknown_values_are_rejected()
    {
        var headers = new[] { "Admission No", "Student Name", "Class", "Status" };
        var a = NextAdmissionNo();
        var b = NextAdmissionNo();

        var bad = await ImportAsync(headers, new[] { new[] { a.ToString(), "Status One", "Nursery", "active" }, new[] { b.ToString(), "Status Two", "Nursery", "Graduated" } }, dryRun: true);
        Assert.Equal(1, bad.GetProperty("failedCount").GetInt32());
        Assert.Contains(Errors(bad), e => e.StartsWith("Row 3:") && e.Contains("Graduated"));

        var result = await ImportAsync(headers, new[] { new[] { a.ToString(), "Status One", "Nursery", "active" }, new[] { b.ToString(), "Status Two", "Nursery", " LEFT " } });
        Assert.Equal(2, result.GetProperty("importedCount").GetInt32());
        Assert.Equal("Active", (await StudentAsync(a))!.Status);
        Assert.Equal("Left", (await StudentAsync(b))!.Status);
    }

    [Fact]
    public async Task Transport_column_and_area_are_matched_like_the_transport_fee_list()
    {
        var area = await CreateTransportAreaAsync(275);
        var headers = new[] { "Admission No", "Student Name", "Class", "Transport", "Transport Area" };
        var number = NextAdmissionNo();

        var result = await ImportAsync(headers, new[] { new[] { number.ToString(), "Transport Rider", "Nursery", "Yes", $"  {area.ToUpperInvariant()} " } });

        Assert.Equal(1, result.GetProperty("importedCount").GetInt32());
        var student = (await StudentAsync(number))!;
        Assert.True(student.TransportOpted);
        Assert.Equal(area, student.TransportArea);
        var transport = await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.StudentId == student.Id && c.ChargeTypeId == "ct-transport").ToListAsync());
        Assert.Equal(12, transport.Count);
        Assert.All(transport, c => Assert.Equal(275m, c.Amount));
    }

    [Fact]
    public async Task Transport_with_an_unknown_or_missing_area_is_a_row_error()
    {
        var headers = new[] { "Admission No", "Student Name", "Class", "Transport (Yes/No)", "Transport Area" };
        var rows = new[]
        {
            new[] { NextAdmissionNo().ToString(), "Route Missing", "Nursery", "Yes", "No Such Route Anywhere" },
            new[] { NextAdmissionNo().ToString(), "Route Blank", "Nursery", "Yes", "" },
        };

        var result = await ImportAsync(headers, rows, dryRun: true);

        Assert.Equal(0, result.GetProperty("importedCount").GetInt32());
        Assert.Equal(2, result.GetProperty("failedCount").GetInt32());
        var errors = Errors(result);
        Assert.Contains(errors, e => e.StartsWith("Row 2:") && e.Contains("No Such Route Anywhere"));
        Assert.Contains(errors, e => e.StartsWith("Row 3:") && e.Contains("Transport area"));
    }

    [Fact]
    public async Task Field_limits_match_the_student_form()
    {
        var headers = new[] { "Admission No", "Student Name", "Class", "Contact No" };
        var rows = new[]
        {
            new[] { NextAdmissionNo().ToString(), new string('x', 201), "Nursery", "" },
            new[] { NextAdmissionNo().ToString(), "Long Contact", "Nursery", "98765 43210 / 91234 56789" },
        };

        var result = await ImportAsync(headers, rows, dryRun: true);

        Assert.Equal(2, result.GetProperty("failedCount").GetInt32());
        var errors = Errors(result);
        Assert.Contains(errors, e => e.StartsWith("Row 2:") && e.Contains("Name"));
        Assert.Contains(errors, e => e.StartsWith("Row 3:") && e.Contains("Contact"));
    }

    [Fact]
    public async Task Blank_rows_are_skipped_and_row_numbers_match_the_sheet()
    {
        var headers = new[] { "Admission No", "Student Name", "Class" };
        var rows = new[]
        {
            new[] { NextAdmissionNo().ToString(), "Blank Row One", "Nursery" },
            new[] { "", "", "" },
            new[] { NextAdmissionNo().ToString(), "Blank Row Two", "No Such Class" },
        };

        var result = await ImportAsync(headers, rows, dryRun: true);

        Assert.Equal(1, result.GetProperty("importedCount").GetInt32());
        Assert.Contains(Errors(result), e => e.StartsWith("Row 4:") && e.Contains("not found"));
    }
}
