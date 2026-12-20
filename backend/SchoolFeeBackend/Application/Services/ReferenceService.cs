using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class ReferenceService
{
    private readonly SchoolFeeContext _db;

    public ReferenceService(SchoolFeeContext db)
    {
        _db = db;
    }

    // Only a SuperAdmin may list every school; Admin and Staff only see their own school.
    public Task<List<SchoolDto>> GetSchoolsAsync(TenantScope scope)
        => scope.ApplySchool(_db.Schools, s => s.Id)
            .Select(s => new SchoolDto(s.Id, s.Name, s.Address, s.DirectorName, s.DirectorPhone, s.PrincipalName, s.PrincipalPhone, s.Location, s.Email, s.AcademicYearStartMonth, s.CurrentAcademicYear, s.Status, s.ReceiptPrefix))
            .ToListAsync();

    /// <summary>One school, or null when it does not exist or is outside the caller's scope.</summary>
    public Task<SchoolDto?> GetSchoolAsync(string id, TenantScope scope)
        => scope.ApplySchool(_db.Schools, s => s.Id)
            .Where(s => s.Id == id)
            .Select(s => new SchoolDto(s.Id, s.Name, s.Address, s.DirectorName, s.DirectorPhone, s.PrincipalName, s.PrincipalPhone, s.Location, s.Email, s.AcademicYearStartMonth, s.CurrentAcademicYear, s.Status, s.ReceiptPrefix))
            .FirstOrDefaultAsync();

    private static SchoolDto ToDto(School school) => new(school.Id, school.Name, school.Address, school.DirectorName, school.DirectorPhone, school.PrincipalName, school.PrincipalPhone, school.Location, school.Email, school.AcademicYearStartMonth, school.CurrentAcademicYear, school.Status, school.ReceiptPrefix);

    /// <summary>
    /// Creates a school. A blank receipt prefix gets the default (<see cref="ReceiptPrefixes.DefaultFor"/>, with a digit
    /// appended while another school holds it); an explicit one must be valid (callers validate the format) and free.
    /// </summary>
    /// <exception cref="InvalidOperationException">The requested receipt prefix is used by another school.</exception>
    public async Task<SchoolDto> CreateSchoolAsync(SchoolCreateRequest request)
    {
        string receiptPrefix;
        if (string.IsNullOrWhiteSpace(request.ReceiptPrefix))
        {
            // Receipt prefixes are unique across ALL schools, so look at every school whatever the caller's filter shows.
            var taken = (await _db.Schools.IgnoreQueryFilters().Select(s => s.ReceiptPrefix).ToListAsync()).ToHashSet(StringComparer.Ordinal);
            receiptPrefix = ReceiptPrefixes.FirstFree(ReceiptPrefixes.DefaultFor(request.Name), taken);
        }
        else
        {
            receiptPrefix = ReceiptPrefixes.Normalize(request.ReceiptPrefix);
            await EnsureReceiptPrefixIsFreeAsync(receiptPrefix, null);
        }

        var school = new School
        {
            ReceiptPrefix = receiptPrefix,
            Name = request.Name,
            Address = request.Address,
            DirectorName = request.DirectorName,
            DirectorPhone = request.DirectorPhone,
            PrincipalName = request.PrincipalName,
            PrincipalPhone = request.PrincipalPhone,
            Location = request.Location,
            Email = request.Email,
            AcademicYearStartMonth = request.AcademicYearStartMonth,
            CurrentAcademicYear = request.CurrentAcademicYear.Trim(),
            Status = request.Status,
        };

        _db.Schools.Add(school);
        await SaveSchoolAsync();
        return ToDto(school);
    }

    private async Task EnsureReceiptPrefixIsFreeAsync(string receiptPrefix, string? exceptSchoolId)
    {
        // Receipt prefixes are unique across ALL schools (unique index), so an Admin editing their own school must also
        // see a clash with another school's prefix here rather than as a database error.
        if (await _db.Schools.IgnoreQueryFilters().AnyAsync(s => s.ReceiptPrefix == receiptPrefix && s.Id != exceptSchoolId))
        {
            throw new InvalidOperationException($"Receipt prefix '{receiptPrefix}' is already used by another school.");
        }
    }

    // Two concurrent saves can both pass the check above; the unique index then decides and the loser gets a conflict.
    private async Task SaveSchoolAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException("This receipt prefix is already used by another school.", ex);
        }
    }

    /// <returns>The updated school, or null when it does not exist or is outside the caller's scope (callers check the role).</returns>
    /// <remarks>A null/blank receipt prefix keeps the current one; whether the caller may change it is checked by the endpoint.</remarks>
    /// <exception cref="InvalidOperationException">The requested receipt prefix is used by another school.</exception>
    public async Task<SchoolDto?> UpdateSchoolAsync(string id, SchoolUpdateRequest request, TenantScope scope)
    {
        var school = await _db.Schools.FindAsync(id);
        if (school is null || !scope.CanAccess(school.Id)) return null;

        if (!string.IsNullOrWhiteSpace(request.ReceiptPrefix))
        {
            var receiptPrefix = ReceiptPrefixes.Normalize(request.ReceiptPrefix);
            if (receiptPrefix != school.ReceiptPrefix)
            {
                await EnsureReceiptPrefixIsFreeAsync(receiptPrefix, school.Id);
                school.ReceiptPrefix = receiptPrefix;
            }
        }

        school.Name = request.Name;
        school.Address = request.Address;
        school.DirectorName = request.DirectorName;
        school.DirectorPhone = request.DirectorPhone;
        school.PrincipalName = request.PrincipalName;
        school.PrincipalPhone = request.PrincipalPhone;
        school.Location = request.Location;
        school.Email = request.Email;
        school.AcademicYearStartMonth = request.AcademicYearStartMonth;
        school.CurrentAcademicYear = request.CurrentAcademicYear.Trim();
        school.Status = request.Status;

        await SaveSchoolAsync();
        return ToDto(school);
    }

    /// <summary>
    /// Null when the academic year is "YYYY-YY" or "YYYY-YYYY" for two consecutive years (e.g. 2026-27, 2026-2027),
    /// otherwise the error. Charge generation reads the first year and charge rules match the text exactly, so anything
    /// else silently generated charges for the wrong year or skipped the school's charge rules.
    /// </summary>
    public static string? ValidateAcademicYear(string? value)
    {
        var match = System.Text.RegularExpressions.Regex.Match(value?.Trim() ?? string.Empty, @"^(\d{4})-(\d{2}|\d{4})$");
        if (match.Success)
        {
            var start = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            var end = match.Groups[2].Value;
            var expected = end.Length == 2 ? ((start + 1) % 100).ToString("00", System.Globalization.CultureInfo.InvariantCulture) : (start + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (start >= 1900 && end == expected)
            {
                return null;
            }
        }

        return "Academic year must be two consecutive years, e.g. 2026-27 or 2026-2027.";
    }

    public Task<List<ClassRoom>> GetClassesAsync(TenantScope scope)
        => scope.ApplySchool(_db.ClassRooms, c => c.SchoolId)
            .OrderBy(c => c.SortOrder)
            .ToListAsync();

    /// <summary>Creates a class in the scope's school (the endpoint has already applied any explicit schoolId with <see cref="TenantScope.TryNarrow"/>).</summary>
    public async Task<ClassRoom> CreateClassAsync(TenantScope scope, ClassRoomCreateRequest request)
    {
        if (scope.SchoolId is null)
        {
            throw new ArgumentException("SchoolId is required to create a class.");
        }

        var targetSchoolId = scope.SchoolId;
        await EnsureClassNameIsFreeAsync(targetSchoolId, request.Name, null);

        var classroom = new ClassRoom
        {
            SchoolId = targetSchoolId,
            Name = request.Name,
            SortOrder = request.SortOrder,
        };

        _db.ClassRooms.Add(classroom);
        await _db.SaveChangesAsync();
        return classroom;
    }

    /// <returns>The class, or null when it does not exist or belongs to a school outside the caller's scope.</returns>
    public async Task<ClassRoom?> UpdateClassAsync(string id, ClassRoomUpdateRequest request, TenantScope scope)
    {
        var classroom = await _db.ClassRooms.FindAsync(id);
        if (classroom is null || !scope.CanAccess(classroom.SchoolId)) return null;

        await EnsureClassNameIsFreeAsync(classroom.SchoolId, request.Name, classroom.Id);

        // Students, fee structures and charge rules keep a copy of the class name (shown in lists, defaulters and new
        // receipts), so a rename is applied to them too. Receipts already issued keep the name they were printed with.
        if (!string.Equals(classroom.Name, request.Name, StringComparison.Ordinal))
        {
            foreach (var student in await _db.Students.Where(s => s.ClassId == id && s.SchoolId == classroom.SchoolId).ToListAsync())
            {
                student.ClassName = request.Name;
                // Only the denormalized copy of the class name changes, not the student: no per-student audit entry.
                _db.Audit.Skip(student);
            }

            foreach (var fee in await _db.FeeStructures.Where(f => f.ClassId == id && f.SchoolId == classroom.SchoolId).ToListAsync())
            {
                fee.ClassName = request.Name;
            }

            foreach (var rule in await _db.ChargeRules.Where(r => r.ClassId == id && r.SchoolId == classroom.SchoolId).ToListAsync())
            {
                rule.ClassName = request.Name;
            }
        }

        classroom.Name = request.Name;
        classroom.SortOrder = request.SortOrder;
        await _db.SaveChangesAsync();
        return classroom;
    }

    /// <summary>
    /// Class names are unique within a school (trimmed, case-insensitive): the import and the UI pick classes by name,
    /// and with two "Class 1" rows students silently landed in whichever one the database returned first.
    /// </summary>
    private async Task EnsureClassNameIsFreeAsync(string schoolId, string name, string? exceptClassId)
    {
        var normalized = name.Trim().ToLowerInvariant();
        var taken = await _db.ClassRooms.AnyAsync(c => c.SchoolId == schoolId && c.Id != exceptClassId && c.Name.Trim().ToLower() == normalized);
        if (taken)
        {
            throw new InvalidOperationException($"A class named '{name.Trim()}' already exists in this school.");
        }
    }

    /// <returns>False when the class does not exist or belongs to a school outside the caller's scope.</returns>
    public async Task<bool> DeleteClassAsync(string id, TenantScope scope)
    {
        var classroom = await _db.ClassRooms.FindAsync(id);
        if (classroom is null || !scope.CanAccess(classroom.SchoolId)) return false;

        // Deleting a class must never cascade into students and their charges/payments (financial records),
        // regardless of role. Students have to be moved to another class first.
        var hasStudents = await _db.Students.AnyAsync(s => s.ClassId == id);
        if (hasStudents)
        {
            throw new InvalidOperationException("This class cannot be deleted because students are assigned to it. Move the students to another class first.");
        }

        if (!scope.IsSuperAdmin)
        {
            var hasFeeStructures = await _db.FeeStructures.AnyAsync(f => f.ClassId == id);
            var hasChargeRules = await _db.ChargeRules.AnyAsync(c => c.ClassId == id);

            if (hasFeeStructures || hasChargeRules)
            {
                throw new InvalidOperationException("This class cannot be deleted because it is in use by students, fee structures, or charge rules.");
            }
        }

        var relatedFeeStructures = await _db.FeeStructures.Where(f => f.ClassId == id).ToListAsync();
        var relatedChargeRules = await _db.ChargeRules.Where(c => c.ClassId == id).ToListAsync();
        _db.FeeStructures.RemoveRange(relatedFeeStructures);
        _db.ChargeRules.RemoveRange(relatedChargeRules);
        _db.ClassRooms.Remove(classroom);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteSchoolAsync(string id, TenantScope scope)
    {
        if (!scope.IsSuperAdmin)
        {
            throw new UnauthorizedAccessException();
        }

        var school = await _db.Schools.FindAsync(id);
        if (school is null) return false;

        var classes = await _db.ClassRooms.Where(c => c.SchoolId == id).ToListAsync();
        var classIds = classes.Select(c => c.Id).ToList();
        var students = await _db.Students.Where(s => s.SchoolId == id).ToListAsync();
        var studentIds = students.Select(s => s.Id).ToList();
        var feeStructures = await _db.FeeStructures.Where(f => f.SchoolId == id).ToListAsync();
        var chargeRules = await _db.ChargeRules.Where(c => c.SchoolId == id).ToListAsync();
        var transportFees = await _db.TransportFees.Where(t => t.SchoolId == id).ToListAsync();
        // Payments (receipts) are financial records and are never hard-deleted as a side effect, voided or not.
        var hasPayments = await _db.Payments.AnyAsync(p => p.SchoolId == id || studentIds.Contains(p.StudentId));
        if (hasPayments)
        {
            throw new InvalidOperationException("This school has payment records and cannot be deleted. Mark the school as Suspended instead.");
        }

        var studentCharges = await _db.StudentCharges.Where(c => c.SchoolId == id || studentIds.Contains(c.StudentId)).ToListAsync();
        var users = await _db.AppUsers.Where(u => u.SchoolId == id).ToListAsync();

        _db.StudentCharges.RemoveRange(studentCharges);
        _db.Students.RemoveRange(students);
        _db.FeeStructures.RemoveRange(feeStructures);
        _db.ChargeRules.RemoveRange(chargeRules);
        _db.TransportFees.RemoveRange(transportFees);
        _db.ClassRooms.RemoveRange(classes);
        _db.AppUsers.RemoveRange(users);
        _db.Schools.Remove(school);
        await _db.SaveChangesAsync();
        return true;
    }
}
