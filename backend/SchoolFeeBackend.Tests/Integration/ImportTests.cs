using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class ImportTests
{
    private static readonly string[] Headers = { "Admission No", "Student Name", "Class", "Father's Name", "Mother's Name" };

    private readonly ApiFactory _factory;

    public ImportTests(ApiFactory factory) => _factory = factory;

    private static string[] Row(int admissionNo, string className = "Nursery", string? name = null, string? father = null, string? mother = null)
        => new[] { admissionNo.ToString(), name ?? $"Import Student {admissionNo}", className, father ?? $"Import Father {admissionNo}", mother ?? $"Import Mother {admissionNo}" };

    private async Task<JsonElement> ImportAsync(IEnumerable<string[]> rows, bool? dryRun = null)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(XlsxBuilder.Build(Headers, rows));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "students.xlsx");
        var url = dryRun is null ? "/api/students/import" : $"/api/students/import?dryRun={dryRun.Value.ToString().ToLowerInvariant()}";
        var response = await _factory.Admin.PostAsync(url, content);
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    private Task<int> CountStudentsAsync(IEnumerable<int> admissionNos)
    {
        var list = admissionNos.ToList();
        return _factory.WithDbAsync(db => db.Students.CountAsync(s => s.SchoolId == ApiFactory.SeedSchoolId && list.Contains(s.AdmissionNo)));
    }

    private static List<string> Errors(JsonElement result) => result.GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToList();

    [Fact]
    public async Task Dry_run_validates_without_saving_anything()
    {
        var numbers = new[] { NextAdmissionNo(), NextAdmissionNo(), NextAdmissionNo() };
        var auditBefore = await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync());
        var duplicateLogsBefore = await _factory.WithDbAsync(db => db.StudentDuplicateLogs.CountAsync());

        var result = await ImportAsync(numbers.Select(n => Row(n)), dryRun: true);

        Assert.Equal(3, result.GetProperty("importedCount").GetInt32());
        Assert.Equal(0, result.GetProperty("failedCount").GetInt32());
        Assert.True(result.GetProperty("dryRun").GetBoolean());
        Assert.Empty(Errors(result));
        Assert.Equal(0, await CountStudentsAsync(numbers));
        Assert.Equal(auditBefore, await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync()));
        Assert.Equal(duplicateLogsBefore, await _factory.WithDbAsync(db => db.StudentDuplicateLogs.CountAsync()));
    }

    [Fact]
    public async Task Dry_run_reports_invalid_rows_and_counts_the_valid_ones()
    {
        var good = NextAdmissionNo();
        var badClass = NextAdmissionNo();
        var existing = await _factory.WithDbAsync(db => db.Students.Where(s => s.SchoolId == ApiFactory.SeedSchoolId).Select(s => s.AdmissionNo).FirstAsync());

        var result = await ImportAsync(new[] { Row(good), Row(badClass, className: "No Such Class"), Row(existing) }, dryRun: true);

        Assert.Equal(1, result.GetProperty("importedCount").GetInt32());
        Assert.Equal(2, result.GetProperty("failedCount").GetInt32());
        var errors = Errors(result);
        Assert.Contains(errors, e => e.StartsWith("Row 3:") && e.Contains("not found"));
        Assert.Contains(errors, e => e.StartsWith("Row 4:") && e.Contains("already exists"));
        Assert.Equal(0, await CountStudentsAsync(new[] { good, badClass }));
    }

    [Fact]
    public async Task One_invalid_row_means_nothing_is_imported()
    {
        var numbers = new[] { NextAdmissionNo(), NextAdmissionNo(), NextAdmissionNo() };
        var rows = new List<string[]> { Row(numbers[0]), Row(numbers[1]), Row(numbers[2], className: "No Such Class") };

        var result = await ImportAsync(rows);

        Assert.Equal(0, result.GetProperty("importedCount").GetInt32());
        Assert.Equal(1, result.GetProperty("failedCount").GetInt32());
        Assert.False(result.GetProperty("dryRun").GetBoolean());
        Assert.Contains(Errors(result), e => e.StartsWith("Row 4:"));
        Assert.Equal(0, await CountStudentsAsync(numbers));

        // Fixing the row imports the whole file, each student with its generated charges and an audit entry.
        rows[2] = Row(numbers[2]);
        var fixedResult = await ImportAsync(rows);
        Assert.Equal(3, fixedResult.GetProperty("importedCount").GetInt32());
        Assert.Equal(0, fixedResult.GetProperty("failedCount").GetInt32());
        Assert.Empty(Errors(fixedResult));

        var imported = await _factory.WithDbAsync(db => db.Students.Where(s => s.SchoolId == ApiFactory.SeedSchoolId && numbers.Contains(s.AdmissionNo)).ToListAsync());
        Assert.Equal(3, imported.Count);
        Assert.All(imported, s => Assert.Equal("cls-nur", s.ClassId));
        foreach (var student in imported)
        {
            var tuition = await _factory.WithDbAsync(db => db.StudentCharges.CountAsync(c => c.StudentId == student.Id && c.ChargeTypeId == "ct-tuition"));
            Assert.Equal(12, tuition);
            var audit = await _factory.WithDbAsync(db => db.AuditLogEntries.SingleAsync(a => a.TableName == "students" && a.RecordId == student.Id));
            Assert.Equal(ApiFactory.AdminUser, audit.ChangedBy);
        }

        // Importing the same file again fails as a whole (every row is now a duplicate).
        var again = await ImportAsync(rows);
        Assert.Equal(0, again.GetProperty("importedCount").GetInt32());
        Assert.Equal(3, again.GetProperty("failedCount").GetInt32());
    }

    [Fact]
    public async Task Duplicates_within_the_file_are_rejected()
    {
        var a = NextAdmissionNo();
        var b = NextAdmissionNo();
        var c = NextAdmissionNo();
        var rows = new[]
        {
            Row(a),
            Row(a, name: "Someone Else"),                                     // same admission number
            Row(b, name: "Twin", father: "Same Father", mother: "Same Mother"),
            Row(c, name: " twin ", father: "same  father", mother: "SAME MOTHER"), // same identity after normalization
        };

        var result = await ImportAsync(rows);

        Assert.Equal(0, result.GetProperty("importedCount").GetInt32());
        Assert.Equal(2, result.GetProperty("failedCount").GetInt32());
        var errors = Errors(result);
        Assert.Contains(errors, e => e.StartsWith("Row 3:") && e.Contains("repeated in the file") && e.Contains("row 2"));
        Assert.Contains(errors, e => e.StartsWith("Row 5:") && e.Contains("repeated in the file") && e.Contains("row 4"));
        Assert.Equal(0, await CountStudentsAsync(new[] { a, b, c }));
    }

    [Fact]
    public async Task Identity_matching_an_existing_student_is_rejected()
    {
        // Seeded students have no mother's name (an incomplete identity never matches), so import one first.
        var first = NextAdmissionNo();
        var token = Guid.NewGuid().ToString("N")[..8];
        var created = await ImportAsync(new[] { Row(first, name: $"Ident {token}", father: $"Father {token}", mother: $"Mother {token}") });
        Assert.Equal(1, created.GetProperty("importedCount").GetInt32());

        var result = await ImportAsync(new[] { Row(NextAdmissionNo(), name: $"IDENT {token}", father: $"father  {token}", mother: $"Mother {token}") }, dryRun: true);

        Assert.Equal(0, result.GetProperty("importedCount").GetInt32());
        Assert.Equal(1, result.GetProperty("failedCount").GetInt32());
        Assert.Contains("identity already exists", Assert.Single(Errors(result)));
    }
}

/// <summary>
/// Writes a minimal single-sheet .xlsx ("Student Master") with inline-string cells. A cell written with
/// <see cref="Date"/> is a real Excel date cell (serial number with the built-in date format 14); "#num:45000" is a plain
/// number cell.
/// </summary>
internal static class XlsxBuilder
{
    public const string DatePrefix = "#date:";
    public const string NumberPrefix = "#num:";

    /// <summary>A real Excel date cell holding this date.</summary>
    public static string Date(DateOnly date) => DatePrefix + (date.DayNumber - new DateOnly(1899, 12, 30).DayNumber);

    private static string Cell(string cellRef, string value)
    {
        if (value.StartsWith(DatePrefix, StringComparison.Ordinal))
        {
            return $"<c r=\"{cellRef}\" s=\"1\"><v>{value[DatePrefix.Length..]}</v></c>";
        }

        if (value.StartsWith(NumberPrefix, StringComparison.Ordinal))
        {
            return $"<c r=\"{cellRef}\"><v>{value[NumberPrefix.Length..]}</v></c>";
        }

        return $"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(value)}</t></is></c>";
    }

    public static byte[] Build(string[] headers, IEnumerable<string[]> rows)
    {
        var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        var rowNumber = 0;
        foreach (var row in new[] { headers }.Concat(rows))
        {
            rowNumber++;
            sheet.Append($"<row r=\"{rowNumber}\">");
            for (var col = 0; col < row.Length; col++)
            {
                var cellRef = $"{(char)('A' + col)}{rowNumber}";
                sheet.Append(Cell(cellRef, row[col]));
            }

            sheet.Append("</row>");
        }

        sheet.Append("</sheetData></worksheet>");

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                + "</Types>");
            Add(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                + "</Relationships>");
            Add(zip, "xl/workbook.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
                + "<sheets><sheet name=\"Student Master\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
                + "</Relationships>");
            Add(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
            // Cell style 1 = built-in number format 14 (a date): the reader returns such cells as a DateTime.
            Add(zip, "xl/styles.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + "<fonts count=\"1\"><font/></fonts><fills count=\"1\"><fill/></fills><borders count=\"1\"><border/></borders>"
                + "<cellStyleXfs count=\"1\"><xf/></cellStyleXfs>"
                + "<cellXfs count=\"2\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
        }

        return stream.ToArray();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
