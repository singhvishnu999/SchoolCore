using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class FeeStructureService
{
    private readonly SchoolFeeContext _db;

    public FeeStructureService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<FeeStructureDto>> GetFeeStructuresAsync(TenantScope scope)
        => scope.ApplySchool(_db.FeeStructures, f => f.SchoolId)
            .Select(f => new FeeStructureDto(f.Id, f.SchoolId, f.ClassId, f.ClassName, f.MonthlyTuitionFee, f.Notes)).ToListAsync();

    public Task<bool> FeeStructureExistsAsync(string schoolId, string classId)
        => _db.FeeStructures.AnyAsync(f => f.SchoolId == schoolId && f.ClassId == classId);

    /// <param name="scope">The caller's scope, already narrowed by any explicit schoolId (see <see cref="TenantScope.TryNarrow"/>).</param>
    public async Task<FeeStructureDto> CreateFeeStructureAsync(TenantScope scope, FeeStructureCreateRequest request)
    {
        var schoolId = scope.SchoolId;
        // DataAnnotations on positional record parameters are not enforced by the endpoint filter, so validate here.
        request = request with { MonthlyTuitionFee = Money.Round(request.MonthlyTuitionFee) };
        if (request.MonthlyTuitionFee <= 0)
        {
            throw new ValidationException("Monthly tuition fee must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(schoolId) && scope.IsSuperAdmin && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to create a fee structure.", nameof(scope));
        }

        await EnsureClassInSchoolAsync(request.ClassId, schoolId);

        if (await FeeStructureExistsAsync(schoolId, request.ClassId))
        {
            throw new InvalidOperationException("Fee structure already exists for this class.");
        }

        var fee = new FeeStructure
        {
            SchoolId = schoolId,
            ClassId = request.ClassId,
            ClassName = request.ClassName,
            MonthlyTuitionFee = request.MonthlyTuitionFee,
            Notes = request.Notes,
        };

        _db.FeeStructures.Add(fee);
        await _db.SaveChangesAsync();
        return new FeeStructureDto(fee.Id, fee.SchoolId, fee.ClassId, fee.ClassName, fee.MonthlyTuitionFee, fee.Notes);
    }

    /// <returns>The updated fee structure, or null when it does not exist or is outside the caller's scope.</returns>
    public async Task<FeeStructureDto?> UpdateFeeStructureAsync(string id, FeeStructureUpdateRequest request, TenantScope scope)
    {
        var fee = await _db.FeeStructures.FindAsync(id);
        if (fee is null || !scope.CanAccess(fee.SchoolId)) return null;

        request = request with { MonthlyTuitionFee = Money.Round(request.MonthlyTuitionFee) };
        if (request.MonthlyTuitionFee <= 0)
        {
            throw new ValidationException("Monthly tuition fee must be greater than zero.");
        }

        await EnsureClassInSchoolAsync(request.ClassId, fee.SchoolId);

        if (await _db.FeeStructures.AnyAsync(f => f.Id != id && f.SchoolId == fee.SchoolId && f.ClassId == request.ClassId))
        {
            throw new InvalidOperationException("A fee structure already exists for this class.");
        }

        fee.ClassId = request.ClassId;
        fee.ClassName = request.ClassName;
        fee.MonthlyTuitionFee = request.MonthlyTuitionFee;
        fee.Notes = request.Notes;
        await _db.SaveChangesAsync();
        return new FeeStructureDto(fee.Id, fee.SchoolId, fee.ClassId, fee.ClassName, fee.MonthlyTuitionFee, fee.Notes);
    }

    public async Task<bool> DeleteFeeStructureAsync(string id, TenantScope scope)
    {
        var fee = await _db.FeeStructures.FindAsync(id);
        if (fee is null || !scope.CanAccess(fee.SchoolId))
        {
            return false;
        }

        _db.FeeStructures.Remove(fee);
        await _db.SaveChangesAsync();
        return true;
    }

    // A fee structure may only point at a class of its own school; another school's class id is rejected like an unknown one.
    private async Task EnsureClassInSchoolAsync(string classId, string schoolId)
    {
        if (!await _db.ClassRooms.AnyAsync(c => c.Id == classId && c.SchoolId == schoolId))
        {
            throw new ValidationException("The selected class does not exist for this school.");
        }
    }
}
