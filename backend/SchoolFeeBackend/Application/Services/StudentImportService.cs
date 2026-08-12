using System.Data;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class StudentImportService
{
    private readonly StudentService _studentService;
    private readonly SchoolFeeContext _db;

    public StudentImportService(StudentService studentService, SchoolFeeContext db)
    {
        _studentService = studentService;
        _db = db;
    }

    public record ImportResult(int ImportedCount, int FailedCount, IEnumerable<string> Errors);

    public async Task<ImportResult> ImportAsync(Stream stream, string? schoolId)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        using var reader = ExcelReaderFactory.CreateReader(stream);
        var conf = new ExcelDataSetConfiguration
        {
            ConfigureDataTable = _ => new ExcelDataTableConfiguration { UseHeaderRow = false }
        };

        var ds = reader.AsDataSet(conf);
        var tables = ds.Tables.Cast<DataTable>()
            .Where(t => t.Rows.Count > 0 && t.Columns.Count > 0)
            .ToList();
        if (!tables.Any())
        {
            return new ImportResult(0, 0, Array.Empty<string>());
        }

        var studentMasterTable = tables.FirstOrDefault(t => string.Equals(t.TableName, "Student Master", StringComparison.OrdinalIgnoreCase));
        if (studentMasterTable is not null)
        {
            tables = new List<DataTable> { studentMasterTable };
        }

        static string NormalizeHeader(string? value)
            => string.Concat(value?.ToLowerInvariant().Where(ch => char.IsLetterOrDigit(ch)) ?? string.Empty);

        var admissionHeaderNames = new[] { "AdmissionNo", "Admission No", "Admission", "Admission Number" };
        var nameHeaderNames = new[] { "Name", "StudentName", "Student Name", "Student Name (auto)" };
        var classHeaderNames = new[] { "Class", "Class Name", "ClassName", "Class Id", "ClassId", "Class (auto)" };

        static bool ContainsHeader(string normalizedValue, string[] headerNames)
            => headerNames.Any(name => NormalizeHeader(name) == normalizedValue);

        var tableHeaderMaps = new List<(DataTable Table, int HeaderRowIndex, Dictionary<string, int> HeaderMap)>();

        foreach (var table in tables)
        {
            for (var headerRowIndex = 0; headerRowIndex < Math.Min(5, table.Rows.Count); headerRowIndex++)
            {
                var headerRow = table.Rows[headerRowIndex];
                var headerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                for (var colIndex = 0; colIndex < table.Columns.Count; colIndex++)
                {
                    var rawValue = headerRow[colIndex]?.ToString();
                    var normalizedValue = NormalizeHeader(rawValue);
                    if (string.IsNullOrWhiteSpace(normalizedValue))
                    {
                        continue;
                    }

                    if (ContainsHeader(normalizedValue, admissionHeaderNames) && !headerMap.ContainsKey("AdmissionNo"))
                    {
                        headerMap["AdmissionNo"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, nameHeaderNames) && !headerMap.ContainsKey("Name"))
                    {
                        headerMap["Name"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, classHeaderNames) && !headerMap.ContainsKey("Class"))
                    {
                        headerMap["Class"] = colIndex;
                    }
                    else if (NormalizeHeader(rawValue) == NormalizeHeader("Transport (Yes/No)") && !headerMap.ContainsKey("TransportOpted"))
                    {
                        headerMap["TransportOpted"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, new[] { "Transport Area", "Transport Area (auto)", "TransportArea", "TransportArea(auto)" }) && !headerMap.ContainsKey("TransportArea"))
                    {
                        headerMap["TransportArea"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, new[] { "Date of Birth", "DOB", "Dob" }) && !headerMap.ContainsKey("Dob"))
                    {
                        headerMap["Dob"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, new[] { "Father's Name", "Father Name", "FatherName" }) && !headerMap.ContainsKey("FatherName"))
                    {
                        headerMap["FatherName"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, new[] { "Mother's Name", "Mother Name", "MotherName" }) && !headerMap.ContainsKey("MotherName"))
                    {
                        headerMap["MotherName"] = colIndex;
                    }
                    else if (NormalizeHeader(rawValue) == NormalizeHeader("Gender") && !headerMap.ContainsKey("Gender"))
                    {
                        headerMap["Gender"] = colIndex;
                    }
                    else if (NormalizeHeader(rawValue) == NormalizeHeader("Address") && !headerMap.ContainsKey("Address"))
                    {
                        headerMap["Address"] = colIndex;
                    }
                    else if (ContainsHeader(normalizedValue, new[] { "Contact No", "ContactNo", "Contact", "Contact Number" }) && !headerMap.ContainsKey("ContactNo"))
                    {
                        headerMap["ContactNo"] = colIndex;
                    }
                    else if (NormalizeHeader(rawValue) == NormalizeHeader("Status") && !headerMap.ContainsKey("Status"))
                    {
                        headerMap["Status"] = colIndex;
                    }
                }

                if (headerMap.ContainsKey("AdmissionNo") && headerMap.ContainsKey("Name") && headerMap.ContainsKey("Class"))
                {
                    tableHeaderMaps.Add((table, headerRowIndex, headerMap));
                    break;
                }
            }
        }

        if (!tableHeaderMaps.Any())
        {
            return new ImportResult(0, 0, new[] { "No worksheet with required student headers was found. Expected headers include Admission No, Student Name, and Class." });
        }

        var imported = 0;
        var failed = 0;
        var errors = new List<string>();

        foreach (var (table, headerRowIndex, headerMap) in tableHeaderMaps)
        {
            static string? GetString(Dictionary<string, int> headerMap, DataRow row, string key)
            {
                if (!headerMap.TryGetValue(key, out var index) || index < 0 || index >= row.Table.Columns.Count)
                {
                    return null;
                }

                var cell = row[index];
                return cell is null || cell == DBNull.Value ? null : cell.ToString()?.Trim();
            }

            static int? GetInt(Dictionary<string, int> headerMap, DataRow row, string key)
            {
                var value = GetString(headerMap, row, key);
                if (string.IsNullOrWhiteSpace(value))
                    return null;

                if (int.TryParse(value, out var result))
                    return result;

                if (decimal.TryParse(value, out var decimalValue))
                    return (int)Math.Round(decimalValue);

                return null;
            }

            for (var rowIndex = headerRowIndex + 1; rowIndex < table.Rows.Count; rowIndex++)
            {
                var row = table.Rows[rowIndex];
                try
                {
                    var rowNumber = rowIndex + 1;
                    var admissionNo = GetInt(headerMap, row, "AdmissionNo");
                    var name = GetString(headerMap, row, "Name");
                    var className = GetString(headerMap, row, "Class");
                    var transportOptedString = GetString(headerMap, row, "TransportOpted");
                    var transportArea = GetString(headerMap, row, "TransportArea");
                    var dob = GetString(headerMap, row, "Dob");
                    var fatherName = GetString(headerMap, row, "FatherName");
                    var motherName = GetString(headerMap, row, "MotherName");
                    var gender = GetString(headerMap, row, "Gender");
                    var address = GetString(headerMap, row, "Address");
                    var contactNo = GetString(headerMap, row, "ContactNo");
                    var status = GetString(headerMap, row, "Status") ?? "Active";

                    if (!admissionNo.HasValue && string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(className) && string.IsNullOrWhiteSpace(transportOptedString) && string.IsNullOrWhiteSpace(transportArea) && string.IsNullOrWhiteSpace(dob) && string.IsNullOrWhiteSpace(fatherName) && string.IsNullOrWhiteSpace(motherName) && string.IsNullOrWhiteSpace(gender) && string.IsNullOrWhiteSpace(address) && string.IsNullOrWhiteSpace(contactNo) && string.IsNullOrWhiteSpace(status))
                    {
                        continue;
                    }

                    if (!admissionNo.HasValue || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(className))
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Missing required fields (AdmissionNo, Name, Class)");
                        continue;
                    }

                    var transportOpted = transportOptedString?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true
                        || transportOptedString?.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true
                        || transportOptedString?.Trim().Equals("1", StringComparison.OrdinalIgnoreCase) == true;

                    var normalizedClassName = className.Trim();
                    var classRoom = await _db.ClassRooms.FirstOrDefaultAsync(c =>
                        c.Id == normalizedClassName ||
                        c.Name == normalizedClassName ||
                        EF.Functions.ILike(c.Name, normalizedClassName) ||
                        EF.Functions.ILike(c.Id, normalizedClassName));
                    if (classRoom is null)
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Class '{className}' not found for row with Name='{name}'");
                        continue;
                    }

                    var request = new StudentCreateRequest(
                        admissionNo.Value,
                        name,
                        classRoom.Id,
                        classRoom.Name,
                        transportOpted,
                        transportArea,
                        null,
                        null,
                        null,
                        false,
                        false,
                        null,
                        dob,
                        fatherName,
                        motherName,
                        gender,
                        address,
                        null,
                        contactNo,
                        null,
                        status,
                        schoolId
                    );

                    var effectiveSchoolId = schoolId ?? request.SchoolId;
                    if (string.IsNullOrWhiteSpace(effectiveSchoolId))
                    {
                        failed++;
                        errors.Add($"SchoolId not specified for row Name='{name}'");
                        continue;
                    }

                    await _studentService.CreateStudentAsync(effectiveSchoolId, request);
                    imported++;
                }
                catch (Exception ex)
                {
                    failed++;
                    errors.Add(ex.Message);
                }
            }
        }

        return new ImportResult(imported, failed, errors);
    }
}
