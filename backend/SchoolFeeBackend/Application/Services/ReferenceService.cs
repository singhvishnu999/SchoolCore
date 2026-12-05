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

    public Task<List<SchoolDto>> GetSchoolsAsync(string? requesterRole, string? requesterSchoolId)
        => _db.Schools
            // Only a SuperAdmin may list every school; Admin and Staff only see their own school.
            .Where(s => requesterRole == "SuperAdmin" || s.Id == requesterSchoolId)
            .Select(s => new SchoolDto(s.Id, s.Name, s.Address, s.DirectorName, s.DirectorPhone, s.PrincipalName, s.PrincipalPhone, s.Location, s.Email, s.AcademicYearStartMonth, s.CurrentAcademicYear, s.Status))
            .ToListAsync();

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

    public async Task<SchoolDto?> UpdateSchoolAsync(string id, SchoolUpdateRequest request)
    {
        var school = await _db.Schools.FindAsync(id);
        if (school is null) return null;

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

    public Task<List<ClassRoom>> GetClassesAsync(string? schoolId)
        => _db.ClassRooms
            .Where(c => schoolId == null || c.SchoolId == schoolId)
            .OrderBy(c => c.SortOrder)
            .ToListAsync();

    public async Task<ClassRoom> CreateClassAsync(string? requesterRole, string? requesterSchoolId, string schoolId, ClassRoomCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(schoolId) && string.IsNullOrWhiteSpace(request.SchoolId))
        {
            throw new ArgumentException("SchoolId is required to create a class.");
        }

        var targetSchoolId = string.IsNullOrWhiteSpace(schoolId) ? request.SchoolId! : schoolId;

        if (requesterRole != "SuperAdmin" && targetSchoolId != requesterSchoolId)
        {
            throw new UnauthorizedAccessException();
        }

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

    public async Task<ClassRoom?> UpdateClassAsync(string id, ClassRoomUpdateRequest request, string? requesterRole, string? requesterSchoolId)
    {
        var classroom = await _db.ClassRooms.FindAsync(id);
        if (classroom is null) return null;

        if (requesterRole != "SuperAdmin" && classroom.SchoolId != requesterSchoolId)
        {
            throw new UnauthorizedAccessException();
        }

        classroom.Name = request.Name;
        classroom.SortOrder = request.SortOrder;
        await _db.SaveChangesAsync();
        return classroom;
    }

    public async Task<bool> DeleteClassAsync(string id, string? requesterRole, string? requesterSchoolId)
    {
        var classroom = await _db.ClassRooms.FindAsync(id);
        if (classroom is null) return false;

        if (requesterRole != "SuperAdmin" && classroom.SchoolId != requesterSchoolId)
        {
            throw new UnauthorizedAccessException();
        }

        // Deleting a class must never cascade into students and their charges/payments (financial records),
        // regardless of role. Students have to be moved to another class first.
        var hasStudents = await _db.Students.AnyAsync(s => s.ClassId == id);
        if (hasStudents)
        {
            throw new InvalidOperationException("This class cannot be deleted because students are assigned to it. Move the students to another class first.");
        }

        if (requesterRole != "SuperAdmin")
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

    public async Task<bool> DeleteSchoolAsync(string id, string? requesterRole)
    {
        if (requesterRole != "SuperAdmin")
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
        var studentCharges = await _db.StudentCharges.Where(c => c.SchoolId == id || studentIds.Contains(c.StudentId)).ToListAsync();
        var payments = await _db.Payments.Where(p => p.SchoolId == id || studentIds.Contains(p.StudentId)).ToListAsync();
        var paymentIds = payments.Select(p => p.Id).ToList();
        var paymentAllocations = await _db.PaymentAllocations.Where(a => paymentIds.Contains(a.PaymentId) || studentCharges.Select(c => c.Id).Contains(a.StudentChargeId)).ToListAsync();
        var users = await _db.AppUsers.Where(u => u.SchoolId == id).ToListAsync();

        _db.PaymentAllocations.RemoveRange(paymentAllocations);
        _db.Payments.RemoveRange(payments);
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
