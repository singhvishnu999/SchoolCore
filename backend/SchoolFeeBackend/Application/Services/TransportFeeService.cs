using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class TransportFeeService
{
    private readonly SchoolFeeContext _db;

    public TransportFeeService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<TransportFeeDto>> GetTransportFeesAsync(TenantScope scope)
        => scope.ApplySchool(_db.TransportFees, t => t.SchoolId)
            .Select(t => new TransportFeeDto(t.Id, t.SchoolId, t.Area, t.MonthlyFee, t.Notes)).ToListAsync();

    public async Task<TransportFeeDto> CreateTransportFeeAsync(string schoolId, TransportFeeCreateRequest request)
    {
        // DataAnnotations on positional record parameters are not enforced by the endpoint filter, so validate here.
        request = request with { MonthlyFee = Money.Round(request.MonthlyFee) };
        if (request.MonthlyFee < 0)
        {
            throw new ValidationException("Monthly fee cannot be negative.");
        }

        await EnsureAreaIsUniqueAsync(schoolId, request.Area, excludeId: null);

        var fee = new TransportFee
        {
            SchoolId = schoolId,
            Area = request.Area,
            MonthlyFee = request.MonthlyFee,
            Notes = request.Notes,
        };

        _db.TransportFees.Add(fee);
        await _db.SaveChangesAsync();
        return new TransportFeeDto(fee.Id, fee.SchoolId, fee.Area, fee.MonthlyFee, fee.Notes);
    }

    /// <returns>The updated transport fee, or null when it does not exist or is outside the caller's scope.</returns>
    public async Task<TransportFeeDto?> UpdateTransportFeeAsync(string id, TransportFeeUpdateRequest request, TenantScope scope)
    {
        var fee = await _db.TransportFees.FindAsync(id);
        if (fee is null || !scope.CanAccess(fee.SchoolId)) return null;

        request = request with { MonthlyFee = Money.Round(request.MonthlyFee) };
        if (request.MonthlyFee < 0)
        {
            throw new ValidationException("Monthly fee cannot be negative.");
        }

        await EnsureAreaIsUniqueAsync(fee.SchoolId, request.Area, excludeId: fee.Id);

        fee.Area = request.Area;
        fee.MonthlyFee = request.MonthlyFee;
        fee.Notes = request.Notes;
        await _db.SaveChangesAsync();
        return new TransportFeeDto(fee.Id, fee.SchoolId, fee.Area, fee.MonthlyFee, fee.Notes);
    }

    // Student transport charges look the fee up by exact area name; with two fees for one area the charge amount
    // would depend on whichever row the database returned first (and there is no delete to undo the mistake).
    private async Task EnsureAreaIsUniqueAsync(string schoolId, string area, string? excludeId)
    {
        if (await _db.TransportFees.AnyAsync(t => t.SchoolId == schoolId && t.Area == area && t.Id != excludeId))
        {
            throw new ValidationException("A transport fee already exists for this area.");
        }
    }
}
