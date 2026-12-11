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

    public Task<List<ChargeRuleDto>> GetChargeRulesAsync(TenantScope scope)
        => scope.ApplySchool(_db.ChargeRules, r => r.SchoolId)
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

    /// <param name="scope">The caller's scope, already narrowed by any explicit schoolId (see <see cref="TenantScope.TryNarrow"/>).</param>
    public async Task<ChargeRuleDto> CreateChargeRuleAsync(TenantScope scope, ChargeRuleCreateRequest request)
    {
        request = request with { Amount = Money.Round(request.Amount) };
        ValidateRuleValues(request);

        var schoolId = scope.SchoolId;
        if (string.IsNullOrWhiteSpace(schoolId) && scope.IsSuperAdmin && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to create a charge rule.", nameof(scope));
        }

        await EnsureClassInSchoolAsync(request.ClassId, schoolId);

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

    /// <param name="scope">The caller's scope: a rule outside it is reported as not found (null).</param>
    /// <param name="targetSchoolId">The school the rule should belong to after the update (the caller's own school for
    /// non-SuperAdmins; for a SuperAdmin the explicit schoolId, else the class's school, else the rule's current school).</param>
    public async Task<ChargeRuleDto?> UpdateChargeRuleAsync(string id, TenantScope scope, string? targetSchoolId, ChargeRuleCreateRequest request)
    {
        request = request with { Amount = Money.Round(request.Amount) };
        ValidateRuleValues(request);

        var rule = await _db.ChargeRules.FindAsync(id);
        if (rule is null || !scope.CanAccess(rule.SchoolId))
        {
            return null;
        }

        var schoolId = scope.IsSuperAdmin ? targetSchoolId : scope.SchoolId;
        if (string.IsNullOrWhiteSpace(schoolId) && scope.IsSuperAdmin && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        schoolId = string.IsNullOrWhiteSpace(schoolId) ? rule.SchoolId : schoolId;
        await EnsureClassInSchoolAsync(request.ClassId, schoolId);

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

    public async Task<bool> DeleteChargeRuleAsync(string id, TenantScope scope)
    {
        var rule = await _db.ChargeRules.FindAsync(id);
        if (rule is null || !scope.CanAccess(rule.SchoolId))
        {
            return false;
        }

        _db.ChargeRules.Remove(rule);
        await _db.SaveChangesAsync();
        return true;
    }

    // A rule may only target a class of its own school; another school's class id is rejected exactly like an unknown one.
    private async Task EnsureClassInSchoolAsync(string? classId, string schoolId)
    {
        if (string.IsNullOrWhiteSpace(classId)) return;
        if (!await _db.ClassRooms.AnyAsync(c => c.Id == classId && c.SchoolId == schoolId))
        {
            throw new ValidationException("The selected class does not exist for this school.");
        }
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

        // Charge generation uses the built-in types by id; startup would only re-create a deleted one.
        if (BuiltInChargeTypes.IsBuiltIn(chargeType.Id))
        {
            throw new InvalidOperationException($"The charge type '{chargeType.Name}' is built in and cannot be deleted.");
        }

        // Charges and rules keep the type id; deleting it would leave them pointing at nothing (no FK guards this).
        var usedByCharges = await _db.StudentCharges.AnyAsync(c => c.ChargeTypeId == id);
        var usedByRules = await _db.ChargeRules.AnyAsync(r => r.ChargeTypeId == id);
        if (usedByCharges || usedByRules)
        {
            var usages = new List<string>();
            if (usedByCharges) usages.Add("student charges");
            if (usedByRules) usages.Add("charge rules");
            throw new InvalidOperationException($"The charge type '{chargeType.Name}' is used by {string.Join(" and ", usages)} and cannot be deleted.");
        }

        _db.ChargeTypes.Remove(chargeType);
        await _db.SaveChangesAsync();
        return true;
    }
}
