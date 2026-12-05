using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class ChargeRuleService
{
    private readonly SchoolFeeContext _db;

    public ChargeRuleService(SchoolFeeContext db)
    {
        _db = db;
    }

    public Task<List<ChargeRuleDto>> GetChargeRulesAsync(string? schoolId)
        => _db.ChargeRules
            .Where(r => schoolId == null || r.SchoolId == schoolId)
            .Select(r => new ChargeRuleDto(r.Id, r.SchoolId, r.ClassId, r.ClassName, r.ChargeTypeId, r.ChargeTypeName, r.MonthIndex, r.Amount, r.Mandatory, r.Remarks, r.AcademicYear)).ToListAsync();

    // DataAnnotations on positional record parameters are not enforced by the endpoint filter, so validate here.
    private static void ValidateRuleValues(ChargeRuleCreateRequest request)
    {
        if (request.Amount <= 0)
        {
            throw new ValidationException("Amount must be greater than zero.");
        }

        // MonthIndex is turned into a due date relative to the academic-year start; outside 1..12 it lands in another year.
        if (request.MonthIndex < 1 || request.MonthIndex > 12)
        {
            throw new ValidationException("Month index must be between 1 and 12.");
        }
    }

    public async Task<ChargeRuleDto> CreateChargeRuleAsync(string? schoolId, ChargeRuleCreateRequest request)
    {
        ValidateRuleValues(request);

        if (string.IsNullOrWhiteSpace(schoolId) && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to create a charge rule.", nameof(schoolId));
        }

        var rule = new ChargeRule
        {
            SchoolId = schoolId,
            ClassId = string.IsNullOrWhiteSpace(request.ClassId) ? null : request.ClassId,
            ClassName = string.IsNullOrWhiteSpace(request.ClassName) ? "All" : request.ClassName,
            ChargeTypeId = request.ChargeTypeId,
            ChargeTypeName = request.ChargeTypeName,
            MonthIndex = request.MonthIndex,
            Amount = request.Amount,
            Mandatory = request.Mandatory,
            Remarks = request.Remarks,
            AcademicYear = request.AcademicYear,
        };

        _db.ChargeRules.Add(rule);
        await _db.SaveChangesAsync();
        return new ChargeRuleDto(rule.Id, rule.SchoolId, rule.ClassId, rule.ClassName, rule.ChargeTypeId, rule.ChargeTypeName, rule.MonthIndex, rule.Amount, rule.Mandatory, rule.Remarks, rule.AcademicYear);
    }

    public async Task<ChargeRuleDto?> UpdateChargeRuleAsync(string id, string? schoolId, ChargeRuleCreateRequest request)
    {
        ValidateRuleValues(request);

        var rule = await _db.ChargeRules.FindAsync(id);
        if (rule is null || (!string.IsNullOrWhiteSpace(schoolId) && rule.SchoolId != schoolId))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(schoolId) && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to update a charge rule.", nameof(schoolId));
        }

        rule.SchoolId = schoolId;
        rule.ClassId = string.IsNullOrWhiteSpace(request.ClassId) ? null : request.ClassId;
        rule.ClassName = string.IsNullOrWhiteSpace(request.ClassName) ? "All" : request.ClassName;
        rule.ChargeTypeId = request.ChargeTypeId;
        rule.ChargeTypeName = request.ChargeTypeName;
        rule.MonthIndex = request.MonthIndex;
        rule.Amount = request.Amount;
        rule.Mandatory = request.Mandatory;
        rule.Remarks = request.Remarks;
        rule.AcademicYear = request.AcademicYear;

        await _db.SaveChangesAsync();
        return new ChargeRuleDto(rule.Id, rule.SchoolId, rule.ClassId, rule.ClassName, rule.ChargeTypeId, rule.ChargeTypeName, rule.MonthIndex, rule.Amount, rule.Mandatory, rule.Remarks, rule.AcademicYear);
    }

    public async Task<bool> DeleteChargeRuleAsync(string id, string? schoolId)
    {
        var rule = await _db.ChargeRules.FindAsync(id);
        if (rule is null || (!string.IsNullOrWhiteSpace(schoolId) && rule.SchoolId != schoolId))
        {
            return false;
        }

        _db.ChargeRules.Remove(rule);
        await _db.SaveChangesAsync();
        return true;
    }

    public Task<List<ChargeTypeDto>> GetChargeTypesAsync()
        => _db.ChargeTypes.Select(ct => new ChargeTypeDto(ct.Id, ct.Name, ct.IsRecurringMonthly)).ToListAsync();

    public Task<bool> ChargeTypeExistsAsync(string name)
        => _db.ChargeTypes.AnyAsync(ct => ct.Name.ToLower() == name.Trim().ToLower());

    public async Task<ChargeTypeDto> CreateChargeTypeAsync(ChargeTypeCreateRequest request)
    {
        var normalizedName = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            throw new ArgumentException("Name is required.", nameof(request.Name));
        }

        if (await ChargeTypeExistsAsync(normalizedName))
        {
            throw new InvalidOperationException("A charge type with this name already exists.");
        }

        var chargeType = new ChargeType
        {
            Name = normalizedName,
            IsRecurringMonthly = request.IsRecurringMonthly,
        };

        _db.ChargeTypes.Add(chargeType);
        await _db.SaveChangesAsync();

        return new ChargeTypeDto(chargeType.Id, chargeType.Name, chargeType.IsRecurringMonthly);
    }

    public async Task<bool> DeleteChargeTypeAsync(string id)
    {
        var chargeType = await _db.ChargeTypes.FindAsync(id);
        if (chargeType is null)
        {
            return false;
        }

        _db.ChargeTypes.Remove(chargeType);
        await _db.SaveChangesAsync();
        return true;
    }
}
