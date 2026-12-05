using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;
using System.Text.RegularExpressions;

namespace SchoolFeeBackend.Application.Services;

public class StudentService
{
    private readonly SchoolFeeContext _db;

    public StudentService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<Student>> GetStudentsAsync(string? classId, string? status, string? search, string? schoolId)
    {
        var query = _db.Students.AsQueryable();
        if (!string.IsNullOrWhiteSpace(schoolId))
        {
            query = query.Where(s => s.SchoolId == schoolId);
        }

        if (!string.IsNullOrWhiteSpace(classId))
        {
            query = query.Where(s => s.ClassId == classId);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(s => s.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim();
            var admissionNo = int.TryParse(normalizedSearch, out var parsed) ? parsed : (int?)null;
            query = query.Where(s => EF.Functions.ILike(s.Name, $"%{normalizedSearch}%") || (admissionNo.HasValue && s.AdmissionNo == admissionNo.Value));
        }

        return query.OrderBy(s => s.AdmissionNo).ToListAsync();
    }

    public async Task<Student?> GetStudentAsync(string id, string? schoolId)
    {
        var student = await _db.Students.FindAsync(id);
        if (student is null || (!string.IsNullOrWhiteSpace(schoolId) && student.SchoolId != schoolId))
        {
            return null;
        }

        return student;
    }

    public async Task<Student> CreateStudentAsync(string? schoolId, StudentCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(schoolId) && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to create a student.", nameof(schoolId));
        }

        var classRoom = await GetSchoolClassAsync(schoolId, request.ClassId);

        await ValidateStudentUniquenessAsync(schoolId, request.AdmissionNo, request.Name, request.FatherName, request.MotherName);

        var student = new Student
        {
            SchoolId = schoolId,
            AdmissionNo = request.AdmissionNo,
            Name = request.Name,
            ClassId = classRoom.Id,
            ClassName = classRoom.Name,
            TransportOpted = request.TransportOpted,
            TransportArea = request.TransportArea,
            AdmissionFee = request.AdmissionFee,
            PreviousSchool = request.PreviousSchool,
            TcNumber = request.TcNumber,
            BirthCertificateSubmitted = request.BirthCertificateSubmitted,
            AadhaarSubmitted = request.AadhaarSubmitted,
            Remarks = request.Remarks,
            Dob = request.Dob,
            FatherName = request.FatherName,
            MotherName = request.MotherName,
            Gender = request.Gender,
            Address = request.Address,
            Village = request.Village,
            ContactNo = request.ContactNo,
            AdmissionDate = request.AdmissionDate,
            Status = request.Status,
        };

        // Student and its generated charges are saved in a single SaveChanges call so that
        // they are committed atomically (no student without charges on partial failure).
        _db.Students.Add(student);
        await GenerateStudentChargesAsync(student, request);
        await _db.SaveChangesAsync();
        return student;
    }

    public async Task<Student?> UpdateStudentAsync(string id, string? schoolId, StudentUpdateRequest request)
    {
        var student = await _db.Students.FindAsync(id);
        if (student is null || (!string.IsNullOrWhiteSpace(schoolId) && student.SchoolId != schoolId))
        {
            return null;
        }

        var classRoom = await GetSchoolClassAsync(student.SchoolId, request.ClassId);

        await ValidateStudentUniquenessAsync(student.SchoolId, request.AdmissionNo, request.Name, request.FatherName, request.MotherName, student.Id);

        student.AdmissionNo = request.AdmissionNo;
        student.Name = request.Name;
        student.ClassId = classRoom.Id;
        student.ClassName = classRoom.Name;
        student.TransportOpted = request.TransportOpted;
        student.TransportArea = request.TransportArea;
        student.AdmissionFee = request.AdmissionFee;
        student.PreviousSchool = request.PreviousSchool;
        student.TcNumber = request.TcNumber;
        student.BirthCertificateSubmitted = request.BirthCertificateSubmitted;
        student.AadhaarSubmitted = request.AadhaarSubmitted;
        student.Remarks = request.Remarks;
        student.Dob = request.Dob;
        student.FatherName = request.FatherName;
        student.MotherName = request.MotherName;
        student.Gender = request.Gender;
        student.Address = request.Address;
        student.Village = request.Village;
        student.ContactNo = request.ContactNo;
        student.AdmissionDate = request.AdmissionDate;
        student.Status = request.Status;

        await _db.SaveChangesAsync();
        return student;
    }

    public async Task<bool> DeleteStudentAsync(string id, string? schoolId)
    {
        var student = await _db.Students.FindAsync(id);
        if (student is null || (!string.IsNullOrWhiteSpace(schoolId) && student.SchoolId != schoolId))
        {
            return false;
        }

        // Never hard-delete financial records (payments/receipts and their allocations) as a side effect
        // of removing a student. Students with payment history should be marked Inactive instead.
        var hasPayments = await _db.Payments.AnyAsync(p => p.StudentId == id);
        if (hasPayments)
        {
            throw new InvalidOperationException("This student has payment records and cannot be deleted. Mark the student as Inactive instead.");
        }

        var charges = await _db.StudentCharges.Where(c => c.StudentId == id).ToListAsync();
        _db.StudentCharges.RemoveRange(charges);

        _db.Students.Remove(student);
        await _db.SaveChangesAsync();
        return true;
    }

    private async Task ValidateStudentUniquenessAsync(string schoolId, int admissionNo, string? name, string? fatherName, string? motherName, string? excludeStudentId = null)
    {
        var existingStudents = await _db.Students
            .Where(s => s.SchoolId == schoolId)
            .Where(s => s.Id != excludeStudentId || excludeStudentId == null)
            .ToListAsync();

        var normalizedName = NormalizeName(name);
        var normalizedFatherName = NormalizeName(fatherName);
        var normalizedMotherName = NormalizeName(motherName);

        var matchedStudent = existingStudents.FirstOrDefault(s =>
            s.AdmissionNo == admissionNo ||
            IsIdentityMatch(s, normalizedName, normalizedFatherName, normalizedMotherName));

        if (matchedStudent is null)
        {
            return;
        }

        var conflictMessages = new List<string>();
        if (matchedStudent.AdmissionNo == admissionNo)
        {
            conflictMessages.Add($"Admission number '{admissionNo}' already exists for another student.");
        }

        if (IsIdentityMatch(matchedStudent, normalizedName, normalizedFatherName, normalizedMotherName))
        {
            conflictMessages.Add($"Student identity already exists for another student.");
        }

        var message = "Student already exists: " + string.Join(" ", conflictMessages);
        var duplicateLog = new StudentDuplicateLog
        {
            SchoolId = schoolId,
            AdmissionNo = admissionNo,
            StudentName = name,
            FatherName = fatherName,
            MotherName = motherName,
            ErrorMessage = message,
        };
        _db.StudentDuplicateLogs.Add(duplicateLog);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Logging the duplicate attempt is best-effort; a failure here must not replace the
            // duplicate error or leave a failed entity tracked that breaks later saves (e.g. during import).
            _db.Entry(duplicateLog).State = EntityState.Detached;
        }

        throw new InvalidOperationException(message);
    }

    private async Task<ClassRoom> GetSchoolClassAsync(string schoolId, string classId)
    {
        var classRoom = await _db.ClassRooms.FirstOrDefaultAsync(c => c.Id == classId && c.SchoolId == schoolId);
        if (classRoom is null)
        {
            throw new InvalidOperationException("The selected class does not exist for this school.");
        }

        return classRoom;
    }

    private static bool IsIdentityMatch(Student student, string normalizedName, string normalizedFatherName, string normalizedMotherName)
    {
        var studentName = NormalizeName(student.Name);
        var studentFatherName = NormalizeName(student.FatherName);
        var studentMotherName = NormalizeName(student.MotherName);

        return (!string.IsNullOrWhiteSpace(normalizedName) && !string.IsNullOrWhiteSpace(studentName) && studentName == normalizedName)
            && (!string.IsNullOrWhiteSpace(normalizedFatherName) && !string.IsNullOrWhiteSpace(studentFatherName) && studentFatherName == normalizedFatherName)
            && (!string.IsNullOrWhiteSpace(normalizedMotherName) && !string.IsNullOrWhiteSpace(studentMotherName) && studentMotherName == normalizedMotherName);
    }

    private static string NormalizeName(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : Regex.Replace(value.Trim().ToLowerInvariant(), "\\s+", " ");

    private async Task GenerateStudentChargesAsync(Student student, StudentCreateRequest request)
    {
        var school = await _db.Schools.FindAsync(student.SchoolId);
        var startMonth = school?.AcademicYearStartMonth is >= 1 and <= 12 ? school.AcademicYearStartMonth : 4;
        DateTime academicStart;
        string academicYear;
        if (!string.IsNullOrWhiteSpace(school?.CurrentAcademicYear)
            && int.TryParse(school.CurrentAcademicYear.Split('-', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), out var startYear)
            && startYear is >= 1900 and <= 9999)
        {
            // Use the school's configured academic year so generated charges match the AcademicYear
            // used by charge rules and bulk tuition generation (e.g. "2026-2027").
            academicStart = new DateTime(startYear, startMonth, 1);
            academicYear = school.CurrentAcademicYear;
        }
        else
        {
            academicStart = GetAcademicYearStartDate(DateTime.UtcNow, startMonth);
            academicYear = GetAcademicYearText(academicStart);
        }

        var feeStructure = await _db.FeeStructures.FirstOrDefaultAsync(f => f.SchoolId == student.SchoolId && f.ClassId == student.ClassId);
        var charges = new List<StudentCharge>();

        if (feeStructure is not null)
        {
            for (var index = 1; index <= 12; index++)
            {
                var due = GetDueDate(academicStart, index);
                charges.Add(new StudentCharge
                {
                    SchoolId = student.SchoolId,
                    StudentId = student.Id,
                    ChargeTypeId = "ct-tuition",
                    ChargeTypeName = "Tuition",
                    Description = $"Tuition — {due:yyyy-MM}",
                    Amount = feeStructure.MonthlyTuitionFee,
                    DueDate = due.ToString("yyyy-MM-dd"),
                    AcademicYear = academicYear,
                    Status = "Active",
                });
            }
        }

        if (student.TransportOpted && !string.IsNullOrWhiteSpace(student.TransportArea))
        {
            var transportFee = await _db.TransportFees.FirstOrDefaultAsync(t => t.SchoolId == student.SchoolId && t.Area == student.TransportArea);
            if (transportFee is not null)
            {
                for (var index = 1; index <= 12; index++)
                {
                    var due = GetDueDate(academicStart, index);
                    charges.Add(new StudentCharge
                    {
                        SchoolId = student.SchoolId,
                        StudentId = student.Id,
                        ChargeTypeId = "ct-transport",
                        ChargeTypeName = "Transport",
                        Description = $"Transport — {transportFee.Area} — {due:yyyy-MM}",
                        Amount = transportFee.MonthlyFee,
                        DueDate = due.ToString("yyyy-MM-dd"),
                        AcademicYear = academicYear,
                        Status = "Active",
                    });
                }
            }
        }

        if (request.AdmissionFee.HasValue && request.AdmissionFee.Value > 0)
        {
            var admissionDate = DateTime.TryParse(request.AdmissionDate, out var parsedDate) ? parsedDate : DateTime.UtcNow;
            charges.Add(new StudentCharge
            {
                SchoolId = student.SchoolId,
                StudentId = student.Id,
                ChargeTypeId = "ct-admission",
                ChargeTypeName = "Admission Fee",
                Description = "Admission fee",
                Amount = request.AdmissionFee.Value,
                DueDate = admissionDate.ToString("yyyy-MM-dd"),
                AcademicYear = academicYear,
                Status = "Active",
            });
        }

        var rules = await _db.ChargeRules
            .Where(r => r.SchoolId == student.SchoolId && r.AcademicYear == academicYear && (r.ClassId == null || r.ClassId == student.ClassId))
            .ToListAsync();

        foreach (var rule in rules)
        {
            var due = GetDueDate(academicStart, rule.MonthIndex);
            charges.Add(new StudentCharge
            {
                SchoolId = student.SchoolId,
                StudentId = student.Id,
                ChargeTypeId = rule.ChargeTypeId,
                ChargeTypeName = rule.ChargeTypeName,
                Description = rule.Remarks ?? rule.ChargeTypeName,
                Amount = rule.Amount,
                DueDate = due.ToString("yyyy-MM-dd"),
                AcademicYear = academicYear,
                Status = "Active",
            });
        }

        if (charges.Any())
        {
            _db.StudentCharges.AddRange(charges);
        }
    }

    private static DateTime GetAcademicYearStartDate(DateTime now, int startMonth)
    {
        var year = now.Month < startMonth ? now.Year - 1 : now.Year;
        return new DateTime(year, startMonth, 1);
    }

    private static string GetAcademicYearText(DateTime academicStart)
        => $"{academicStart:yyyy}-{academicStart.AddYears(1):yy}";

    private static DateTime GetDueDate(DateTime academicStart, int monthIndex, int day = 5)
    {
        var month = academicStart.AddMonths(monthIndex - 1);
        var dayInMonth = Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month));
        return new DateTime(month.Year, month.Month, dayInMonth);
    }
}
