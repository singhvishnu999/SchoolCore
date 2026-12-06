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
            .Select(s => new SchoolDto(s.Id, s.Name, s.Address, s.DirectorName, s.DirectorPhone, s.PrincipalName, s.PrincipalPhone, s.Location, s.Email, s.AcademicYearStartMonth, s.CurrentAcademicYear, s.Status))
            .ToListAsync();

    /// <summary>One school, or null when it does not exist or is outside the caller's scope.</summary>
    public Task<SchoolDto?> GetSchoolAsync(string id, TenantScope scope)
        => scope.ApplySchool(_db.Schools, s => s.Id)
            .Where(s => s.Id == id)
            .Select(s => new SchoolDto(s.Id, s.Name, s.Address, s.DirectorName, s.DirectorPhone, s.PrincipalName, s.PrincipalPhone, s.Location, s.Email, s.AcademicYearStartMonth, s.CurrentAcademicYear, s.Status))
            .FirstOrDefaultAsync();

    public async Task<SchoolDto> CreateSchoolAsync(SchoolCreateRequest request)
    {
        var school = new School
        {
            Name = request.Name,
            Address = request.Address,
            DirectorName = request.DirectorName,
            DirectorPhone = request.DirectorPhone,
            PrincipalName = request.PrincipalName,
            PrincipalPhone = request.PrincipalPhone,
            Location = request.Location,
            Email = request.Email,
            AcademicYearStartMonth = request.AcademicYearStartMonth,
            CurrentAcademicYear = request.CurrentAcademicYear,
            Status = request.Status,
        };

        _db.Schools.Add(school);
        await _db.SaveChangesAsync();
        return new SchoolDto(school.Id, school.Name, school.Address, school.DirectorName, school.DirectorPhone, school.PrincipalName, school.PrincipalPhone, school.Location, school.Email, school.AcademicYearStartMonth, school.CurrentAcademicYear, school.Status);
    }

    /// <returns>The updated school, or null when it does not exist or is outside the caller's scope (callers check the role).</returns>
    public async Task<SchoolDto?> UpdateSchoolAsync(string id, SchoolUpdateRequest request, TenantScope scope)
    {
        var school = await _db.Schools.FindAsync(id);
        if (school is null || !scope.CanAccess(school.Id)) return null;

        school.Name = request.Name;
        school.Address = request.Address;
        school.DirectorName = request.DirectorName;
        school.DirectorPhone = request.DirectorPhone;
        school.PrincipalName = request.PrincipalName;
        school.PrincipalPhone = request.PrincipalPhone;
        school.Location = request.Location;
        school.Email = request.Email;
        school.AcademicYearStartMonth = request.AcademicYearStartMonth;
        school.CurrentAcademicYear = request.CurrentAcademicYear;
        school.Status = request.Status;

        await _db.SaveChangesAsync();
        return new SchoolDto(school.Id, school.Name, school.Address, school.DirectorName, school.DirectorPhone, school.PrincipalName, school.PrincipalPhone, school.Location, school.Email, school.AcademicYearStartMonth, school.CurrentAcademicYear, school.Status);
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

        classroom.Name = request.Name;
        classroom.SortOrder = request.SortOrder;
        await _db.SaveChangesAsync();
        return classroom;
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
