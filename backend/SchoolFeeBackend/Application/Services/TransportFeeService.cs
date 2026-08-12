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

    public Task<List<TransportFeeDto>> GetTransportFeesAsync(string? schoolId)
        => _db.TransportFees
            .Where(t => schoolId == null || t.SchoolId == schoolId)
            .Select(t => new TransportFeeDto(t.Id, t.SchoolId, t.Area, t.MonthlyFee, t.Notes)).ToListAsync();

    public async Task<TransportFeeDto> CreateTransportFeeAsync(string schoolId, TransportFeeCreateRequest request)
    {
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

    public async Task<TransportFeeDto?> UpdateTransportFeeAsync(string id, TransportFeeUpdateRequest request)
    {
        var fee = await _db.TransportFees.FindAsync(id);
        if (fee is null) return null;

        fee.Area = request.Area;
        fee.MonthlyFee = request.MonthlyFee;
        fee.Notes = request.Notes;
        await _db.SaveChangesAsync();
        return new TransportFeeDto(fee.Id, fee.SchoolId, fee.Area, fee.MonthlyFee, fee.Notes);
    }
}
