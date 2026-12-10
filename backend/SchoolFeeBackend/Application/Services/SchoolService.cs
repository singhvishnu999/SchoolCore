using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;

namespace SchoolFeeBackend.Application.Services;

public class SchoolService
{
    private readonly SchoolFeeContext _db;

    public SchoolService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<SchoolDto>> GetSchoolsAsync()
        => _db.Schools.Select(s => new SchoolDto(s.Id, s.Name, s.Address, s.DirectorName, s.DirectorPhone, s.PrincipalName, s.PrincipalPhone, s.Location, s.Email, s.AcademicYearStartMonth, s.CurrentAcademicYear, s.Status, s.ReceiptPrefix)).ToListAsync();
}
