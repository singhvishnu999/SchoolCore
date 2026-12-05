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

    public Task<List<FeeStructureDto>> GetFeeStructuresAsync(string? schoolId)
        => _db.FeeStructures
            .Where(f => schoolId == null || f.SchoolId == schoolId)
            .Select(f => new FeeStructureDto(f.Id, f.SchoolId, f.ClassId, f.ClassName, f.MonthlyTuitionFee, f.Notes)).ToListAsync();

    public Task<bool> FeeStructureExistsAsync(string schoolId, string classId)
        => _db.FeeStructures.AnyAsync(f => f.SchoolId == schoolId && f.ClassId == classId);

    public async Task<FeeStructureDto> CreateFeeStructureAsync(string? schoolId, FeeStructureCreateRequest request)
    {
        // DataAnnotations on positional record parameters are not enforced by the endpoint filter, so validate here.
        if (request.MonthlyTuitionFee <= 0)
        {
            throw new ValidationException("Monthly tuition fee must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(schoolId) && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to create a fee structure.", nameof(schoolId));
        }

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

    public async Task<FeeStructureDto?> UpdateFeeStructureAsync(string id, FeeStructureUpdateRequest request)
    {
        var fee = await _db.FeeStructures.FindAsync(id);
        if (fee is null) return null;

        if (request.MonthlyTuitionFee <= 0)
        {
            throw new ValidationException("Monthly tuition fee must be greater than zero.");
        }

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

    public async Task<bool> DeleteFeeStructureAsync(string id, string? requesterSchoolId)
    {
        var fee = await _db.FeeStructures.FindAsync(id);
        if (fee is null || (!string.IsNullOrWhiteSpace(requesterSchoolId) && fee.SchoolId != requesterSchoolId))
        {
            return false;
        }

        _db.FeeStructures.Remove(fee);
        await _db.SaveChangesAsync();
        return true;
    }
}
