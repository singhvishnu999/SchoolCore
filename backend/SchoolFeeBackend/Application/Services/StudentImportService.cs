using System.Data;
using System.Globalization;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Infrastructure;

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

    private const long MaxFileSizeBytes = 10 * 1024 * 1024;
    private const int MaxDataRows = 5000;
    private static readonly string[] AllowedStatuses = { "Active", "Left", "Alumni" };

    /// <summary>
    /// Validates every row first (required fields, class, duplicates within the file and against the school's existing
    /// students). With dryRun nothing is saved and ImportedCount is the number of valid rows. Otherwise the import is
    /// all-or-nothing: if any row fails nothing is saved and the errors are returned; if all rows are valid every student,
    /// its generated charges and its audit entry are saved in one transaction.
    /// </summary>
    public async Task<ImportResult> ImportAsync(Stream stream, string? schoolId, bool dryRun = false, string? changedBy = null)
    {
        if (string.IsNullOrWhiteSpace(schoolId))
        {
            return new ImportResult(0, 0, new[] { "SchoolId is required to import students." }, dryRun);
        }

        if (stream.CanSeek && stream.Length > MaxFileSizeBytes)
        {
            return new ImportResult(0, 0, new[] { $"The file is too large. Maximum allowed size is {MaxFileSizeBytes / (1024 * 1024)} MB." }, dryRun);
        }

        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        DataSet ds;
        try
        {
            using var reader = ExcelReaderFactory.CreateReader(stream);
            var conf = new ExcelDataSetConfiguration
            {
                ConfigureDataTable = _ => new ExcelDataTableConfiguration { UseHeaderRow = false }
            };

            ds = reader.AsDataSet(conf);
        }
        catch (Exception)
        {
            return new ImportResult(0, 0, new[] { "The uploaded file could not be read. Please upload a valid Excel file (.xlsx or .xls)." }, dryRun);
        }

        var tables = ds.Tables.Cast<DataTable>()
            .Where(t => t.Rows.Count > 0 && t.Columns.Count > 0)
            .ToList();
        if (!tables.Any())
        {
            return new ImportResult(0, 0, Array.Empty<string>(), dryRun);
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
                    else if (ContainsHeader(normalizedValue, new[] { "Transport (Yes/No)", "Transport", "Transport Opted", "TransportOpted" }) && !headerMap.ContainsKey("TransportOpted"))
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
            return new ImportResult(0, 0, new[] { "No worksheet with required student headers was found. Expected headers include Admission No, Student Name, and Class." }, dryRun);
        }

        var totalDataRows = tableHeaderMaps.Sum(map => map.Table.Rows.Count - map.HeaderRowIndex - 1);
        if (totalDataRows > MaxDataRows)
        {
            return new ImportResult(0, 0, new[] { $"The file contains {totalDataRows} rows. A maximum of {MaxDataRows} rows can be imported at once." }, dryRun);
        }

        // Classes are resolved only within the target school (class names such as "Class 1" repeat across schools).
        var schoolClasses = await _db.ClassRooms
            .AsNoTracking()
            .Where(c => c.SchoolId == schoolId)
            .ToListAsync();

        // Transport areas are matched like class names (trimmed, case-insensitive) and stored with the fee list's
        // spelling, because charge generation looks the area up exactly: an unmatched area silently got no transport fee.
        var transportAreas = await _db.TransportFees
            .AsNoTracking()
            .Where(t => t.SchoolId == schoolId)
            .Select(t => t.Area)
            .ToListAsync();

        // Loaded once for the whole file (not per row): duplicate checks and charge generation inputs.
        var existingStudents = await _db.Students
            .AsNoTracking()
            .Where(s => s.SchoolId == schoolId)
            .Select(s => new { s.AdmissionNo, s.Name, s.FatherName, s.MotherName })
            .ToListAsync();
        var existingAdmissionNos = existingStudents.Select(s => s.AdmissionNo).ToHashSet();
        var existingIdentities = existingStudents
            .Select(s => StudentService.IdentityKey(s.Name, s.FatherName, s.MotherName))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var admissionNoRowsInFile = new Dictionary<int, int>();
        var identityRowsInFile = new Dictionary<string, int>(StringComparer.Ordinal);

        var validRows = new List<(StudentCreateRequest Request, ClassRoom ClassRoom)>();
        var today = _studentService.Today;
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
                if (cell is null || cell == DBNull.Value)
                {
                    return null;
                }

                if (cell is DateTime dateValue)
                {
                    return dateValue.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                return Convert.ToString(cell, CultureInfo.InvariantCulture)?.Trim();
            }

            static int? GetInt(Dictionary<string, int> headerMap, DataRow row, string key)
            {
                var value = GetString(headerMap, row, key);
                if (string.IsNullOrWhiteSpace(value))
                    return null;

                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
                    return result;

                // Numeric Excel cells arrive as doubles (e.g. "1001" or "1001.0"); only accept whole numbers.
                if (decimal.TryParse(value, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var decimalValue)
                    && decimalValue == decimal.Truncate(decimalValue)
                    && decimalValue >= int.MinValue && decimalValue <= int.MaxValue)
                    return (int)decimalValue;

                return null;
            }

            for (var rowIndex = headerRowIndex + 1; rowIndex < table.Rows.Count; rowIndex++)
            {
                var row = table.Rows[rowIndex];
                var rowNumber = rowIndex + 1;
                try
                {
                    var admissionNo = GetInt(headerMap, row, "AdmissionNo");
                    var admissionNoText = GetString(headerMap, row, "AdmissionNo");
                    var name = GetString(headerMap, row, "Name");
                    var className = GetString(headerMap, row, "Class");
                    var transportOptedString = GetString(headerMap, row, "TransportOpted");
                    var transportArea = GetString(headerMap, row, "TransportArea");
                    // A real Excel date cell arrives as a DateTime (GetString writes it yyyy-MM-dd); text is read by
                    // StudentDates.TryParseLenient. A bare number (a date cell that lost its date format) is rejected.
                    var dobText = GetString(headerMap, row, "Dob");
                    var fatherName = GetString(headerMap, row, "FatherName");
                    var motherName = GetString(headerMap, row, "MotherName");
                    var gender = GetString(headerMap, row, "Gender");
                    var address = GetString(headerMap, row, "Address");
                    var contactNo = GetString(headerMap, row, "ContactNo");
                    var statusText = GetString(headerMap, row, "Status");

                    if (string.IsNullOrWhiteSpace(admissionNoText) && string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(className) && string.IsNullOrWhiteSpace(transportOptedString) && string.IsNullOrWhiteSpace(transportArea) && string.IsNullOrWhiteSpace(dobText) && string.IsNullOrWhiteSpace(fatherName) && string.IsNullOrWhiteSpace(motherName) && string.IsNullOrWhiteSpace(gender) && string.IsNullOrWhiteSpace(address) && string.IsNullOrWhiteSpace(contactNo) && string.IsNullOrWhiteSpace(statusText))
                    {
                        continue;
                    }

                    // Stored in the exact spelling the app filters on ("active" was saved as-is and then missing from
                    // the Active student list, dashboards and bulk tuition).
                    var status = string.IsNullOrWhiteSpace(statusText) ? "Active" : AllowedStatuses.FirstOrDefault(s => string.Equals(s, statusText, StringComparison.OrdinalIgnoreCase));
                    if (status is null)
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Status '{statusText}' is not valid. Use {string.Join(", ", AllowedStatuses)}");
                        continue;
                    }

                    if (!admissionNo.HasValue || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(className))
                    {
                        failed++;
                        errors.Add(!string.IsNullOrWhiteSpace(admissionNoText) && !admissionNo.HasValue
                            ? $"Row {rowNumber}: Admission number '{admissionNoText}' is not a valid whole number"
                            : $"Row {rowNumber}: Missing required fields (AdmissionNo, Name, Class)");
                        continue;
                    }

                    if (admissionNo.Value <= 0)
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Admission number must be greater than zero");
                        continue;
                    }

                    // Same limits as the student form, so an imported student can be edited and saved later.
                    if (name.Length is < 2 or > 200)
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Name must be between 2 and 200 characters");
                        continue;
                    }

                    if (contactNo is { Length: > 20 })
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Contact No must be at most 20 characters");
                        continue;
                    }

                    string? dob = null;
                    if (!string.IsNullOrWhiteSpace(dobText))
                    {
                        if (!StudentDates.TryParseLenient(dobText, out var birthDate))
                        {
                            failed++;
                            errors.Add($"Row {rowNumber}: Date of birth '{dobText}' is not a valid date. Use {StudentDates.AcceptedFormats}");
                            continue;
                        }

                        if (birthDate > today)
                        {
                            failed++;
                            errors.Add($"Row {rowNumber}: Date of birth '{dobText}' is in the future");
                            continue;
                        }

                        dob = IsoDate.ToText(birthDate);
                    }

                    var transportOpted = transportOptedString?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true
                        || transportOptedString?.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true
                        || transportOptedString?.Trim().Equals("1", StringComparison.OrdinalIgnoreCase) == true;

                    if (transportOpted)
                    {
                        if (string.IsNullOrWhiteSpace(transportArea))
                        {
                            failed++;
                            errors.Add($"Row {rowNumber}: Transport area is required when transport is Yes");
                            continue;
                        }

                        var matchedArea = transportAreas.FirstOrDefault(a => string.Equals(a?.Trim(), transportArea.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (matchedArea is null)
                        {
                            failed++;
                            errors.Add($"Row {rowNumber}: Transport area '{transportArea}' not found in the school's transport fees");
                            continue;
                        }

                        transportArea = matchedArea;
                    }

                    var normalizedClassName = className.Trim();
                    var classRoom = schoolClasses.FirstOrDefault(c => string.Equals(c.Id, normalizedClassName, StringComparison.OrdinalIgnoreCase))
                        ?? schoolClasses.FirstOrDefault(c => string.Equals(c.Name?.Trim(), normalizedClassName, StringComparison.OrdinalIgnoreCase));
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

                    var conflicts = new List<string>();
                    if (existingAdmissionNos.Contains(admissionNo.Value))
                    {
                        conflicts.Add($"Admission number '{admissionNo.Value}' already exists for another student.");
                    }
                    else if (admissionNoRowsInFile.TryGetValue(admissionNo.Value, out var firstAdmissionRow))
                    {
                        conflicts.Add($"Admission number '{admissionNo.Value}' is repeated in the file (first used on row {firstAdmissionRow}).");
                    }

                    var identityKey = StudentService.IdentityKey(name, fatherName, motherName);
                    if (identityKey is not null)
                    {
                        if (existingIdentities.Contains(identityKey))
                        {
                            conflicts.Add("Student identity already exists for another student.");
                        }
                        else if (identityRowsInFile.TryGetValue(identityKey, out var firstIdentityRow))
                        {
                            conflicts.Add($"The same student (name, father's and mother's name) is repeated in the file (first on row {firstIdentityRow}).");
                        }
                    }

                    admissionNoRowsInFile.TryAdd(admissionNo.Value, rowNumber);
                    if (identityKey is not null)
                    {
                        identityRowsInFile.TryAdd(identityKey, rowNumber);
                    }

                    if (conflicts.Count > 0)
                    {
                        failed++;
                        errors.Add($"Row {rowNumber}: Student already exists: {string.Join(" ", conflicts)}");
                        continue;
                    }

                    validRows.Add((request, classRoom));
                }
                catch (Exception ex)
                {
                    failed++;
                    errors.Add($"Row {rowNumber}: {ExceptionMessageMapper.ToUserMessage(ex)}");
                }
            }
        }

        if (dryRun)
        {
            return new ImportResult(validRows.Count, failed, errors, DryRun: true);
        }

        if (failed > 0)
        {
            // All-or-nothing: one bad row means nothing is imported, so the file can be fixed and uploaded again.
            errors.Add($"No students were imported because {failed} row(s) failed validation. Fix the rows above and upload the file again.");
            return new ImportResult(0, failed, errors);
        }

        if (validRows.Count == 0)
        {
            return new ImportResult(0, 0, errors);
        }

        var context = await _studentService.LoadChargeContextAsync(schoolId);
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            foreach (var (request, classRoom) in validRows)
            {
                var student = StudentService.BuildStudent(schoolId, classRoom, request);
                _studentService.AddStudentWithCharges(student, request, context, changedBy, "Student imported from file");
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex)
        {
            // E.g. a student with one of these admission numbers was created concurrently (unique index).
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();
            return new ImportResult(0, validRows.Count, new[] { $"No students were imported: {ExceptionMessageMapper.ToUserMessage(ex)}" });
        }

        return new ImportResult(validRows.Count, 0, errors);
    }
}
