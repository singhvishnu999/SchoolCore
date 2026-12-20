using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

/// <summary>The rollover cannot run in the school's current state (already on the target year, or changed since the preview).</summary>
public sealed class RolloverConflictException(string message) : Exception(message);

/// <summary>
/// "Start new academic year": moves a school from its current academic year to the next one.
/// <list type="bullet">
/// <item>Every Active student is promoted to the next class by the class mapping (the last class leaves as Alumni), or by
/// a per-student override detained (same class), marked Left, or graduated (Alumni). Left/Alumni students are untouched.</item>
/// <item>The school's current year becomes the next year and the new year's charges are generated for every student who
/// is still Active, by the same rules as a new student's (monthly tuition by class fee structure, monthly transport by
/// area, the year's charge rules), starting at the school's academic-year start month.</item>
/// <item>Old-year charges and payments are never changed or deleted: unpaid old dues stay in the student's balance.</item>
/// <item>Everything (students, charges, copied rules, school year, history row, audit) is one transaction under the ledger
/// lock; a second run into the same year is refused (409) by the year check and the unique history index.</item>
/// </list>
/// Fee structures (per class) and transport fees (per area) have no academic year and simply apply to the new year;
/// charge rules are per academic year and are optionally copied from the current year when the new year has none.
/// </summary>
public class AcademicYearRolloverService
{
    public const string Promote = "Promote";
    public const string Detain = "Detain";
    public const string Leave = "Leave";
    public const string Graduate = "Graduate";
    public static readonly IReadOnlyList<string> Actions = new[] { Promote, Detain, Leave, Graduate };

    private const string SchoolsTable = "schools";

    private readonly SchoolFeeContext _db;
    private readonly StudentService _students;
    private readonly SchoolClock _clock;

    public AcademicYearRolloverService(SchoolFeeContext db, StudentService students, SchoolClock? clock = null)
    {
        _db = db;
        _students = students;
        _clock = clock ?? SchoolClock.System;
    }

    // ---------------------------------------------------------------- preview

    /// <returns>Null when the school does not exist or is outside the caller's scope.</returns>
    public async Task<RolloverPreviewDto?> PreviewAsync(string schoolId, TenantScope scope)
    {
        var school = await FindSchoolAsync(schoolId, scope, track: false);
        if (school is null) return null;

        var targetYear = TargetYearOf(school);
        var newYearStart = StartOf(school, targetYear);
        var classes = OrderClasses(await _db.ClassRooms.AsNoTracking().Where(c => c.SchoolId == school.Id).ToListAsync());
        var feeByClass = (await _db.FeeStructures.AsNoTracking().Where(f => f.SchoolId == school.Id).ToListAsync())
            .GroupBy(f => f.ClassId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().MonthlyTuitionFee, StringComparer.Ordinal);
        var students = await ActiveStudentsAsync(school.Id, track: false);
        var outstanding = await OutstandingBeforeAsync(school.Id, newYearStart);
        var defaults = DefaultMapping(classes);
        var classOrder = classes.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var countByClass = students.GroupBy(s => s.ClassId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var classById = classes.ToDictionary(c => c.Id, StringComparer.Ordinal);

        var classDtos = classes.Select(c =>
        {
            var next = defaults[c.Id] is { } nextId ? classById[nextId] : null;
            var hasFee = feeByClass.TryGetValue(c.Id, out var fee);
            return new RolloverClassDto(c.Id, c.Name, c.SortOrder, countByClass.GetValueOrDefault(c.Id), next?.Id, next?.Name, hasFee, hasFee ? fee : null);
        }).ToList();

        var studentDtos = students
            .OrderBy(s => classOrder.GetValueOrDefault(s.ClassId, int.MaxValue))
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.AdmissionNo)
            .Select(s => new RolloverStudentDto(
                s.Id, s.AdmissionNo, s.Name, s.FatherName, s.ClassId, s.ClassName,
                s.TransportOpted && !string.IsNullOrWhiteSpace(s.TransportArea) ? s.TransportArea : null,
                outstanding.GetValueOrDefault(s.Id),
                defaults.TryGetValue(s.ClassId, out var to) && to is null ? Graduate : Promote))
            .ToList();

        var (currentRules, targetRules) = await CountRulesAsync(school.Id, school.CurrentAcademicYear, targetYear);
        var warnings = new List<string>();
        var today = _clock.Today;
        if (newYearStart > today.AddMonths(2))
        {
            warnings.Add($"The {targetYear} academic year starts on {IsoDate.ToText(newYearStart)}, more than two months from today. Run this close to the start of the new year.");
        }

        foreach (var c in classDtos.Where(c => c.StudentCount > 0 && c.NextClassId is { } next && !feeByClass.ContainsKey(next)))
        {
            warnings.Add($"{c.NextClassName} has no fee structure: students promoted into it from {c.ClassName} will get no tuition charges. Add one under Fee Structures first.");
        }

        if (targetRules == 0 && currentRules > 0)
        {
            warnings.Add($"{targetYear} has no charge rules yet. {currentRules} rule(s) of {school.CurrentAcademicYear} can be copied to the new year.");
        }

        return new RolloverPreviewDto(
            school.Id, school.Name, school.CurrentAcademicYear, targetYear, school.AcademicYearStartMonth, newYearStart,
            classDtos, studentDtos, Money.Round(studentDtos.Sum(s => s.OutstandingBalance)), currentRules, targetRules, warnings);
    }

    /// <returns>Null when the school does not exist or is outside the caller's scope.</returns>
    public async Task<List<RolloverSummaryDto>?> HistoryAsync(string schoolId, TenantScope scope)
    {
        var school = await FindSchoolAsync(schoolId, scope, track: false);
        if (school is null) return null;

        var rows = await _db.AcademicYearRollovers.AsNoTracking()
            .Where(r => r.SchoolId == school.Id)
            .OrderByDescending(r => r.RunAt)
            .ToListAsync();
        return rows.Select(ToDto).ToList();
    }

    // ---------------------------------------------------------------- execute

    /// <returns>Null when the school does not exist or is outside the caller's scope.</returns>
    /// <exception cref="ValidationException">The request is invalid (400).</exception>
    /// <exception cref="RolloverConflictException">The school is not on the expected year any more, or already rolled into the target year (409).</exception>
    public async Task<RolloverSummaryDto?> ExecuteAsync(string schoolId, RolloverExecuteRequest request, TenantScope scope)
    {
        if (await FindSchoolAsync(schoolId, scope, track: false) is null) return null;

        await using var transaction = await _db.Database.BeginTransactionAsync();
        // Serializes with payments, voids, charge edits and other rollovers: balances and charges are read and written
        // here, and a second rollover started at the same time waits and then sees the new year (409).
        await PaymentService.LockLedgerAsync(_db);

        // Read again under the lock: another rollover may have committed meanwhile.
        var school = await FindSchoolAsync(schoolId, scope, track: true) ?? throw new RolloverConflictException("The school no longer exists.");
        await _db.Entry(school).ReloadAsync();

        var fromYear = school.CurrentAcademicYear;
        var targetYear = TargetYearOf(school);
        if (!AcademicYears.AreSame(request.ExpectedCurrentAcademicYear, fromYear))
        {
            throw new RolloverConflictException($"The school is on academic year {fromYear}, not {request.ExpectedCurrentAcademicYear?.Trim()}: it was changed (or the new year was already started) since this preview. Reload the page.");
        }

        if (!AcademicYears.AreSame(request.TargetAcademicYear, targetYear))
        {
            throw new ValidationException($"The new academic year after {fromYear} must be {targetYear}.");
        }

        var targetSpellings = AcademicYears.Variants(targetYear).ToList();
        if (await _db.AcademicYearRollovers.AnyAsync(r => r.SchoolId == school.Id && targetSpellings.Contains(r.ToYear)))
        {
            throw new RolloverConflictException($"Academic year {targetYear} was already started for this school.");
        }

        var newYearStart = StartOf(school, targetYear);
        var classes = await _db.ClassRooms.AsNoTracking().Where(c => c.SchoolId == school.Id).ToListAsync();
        var classById = classes.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var students = await ActiveStudentsAsync(school.Id, track: true);
        var mapping = ValidateMapping(request.ClassMappings, classById, students);
        var overrides = ValidateOverrides(request.StudentOverrides, students);

        // Measured before anything changes: what the school's students still owe from before the new year.
        var outstanding = await OutstandingBeforeAsync(school.Id, newYearStart);
        var oldDues = Money.Round(students.Sum(s => outstanding.GetValueOrDefault(s.Id)));

        int promoted = 0, detained = 0, graduated = 0, left = 0;
        foreach (var student in students)
        {
            var action = overrides.GetValueOrDefault(student.Id) ?? Promote;
            var fromClass = student.ClassName;
            if (action == Promote)
            {
                var to = mapping[student.ClassId];
                if (to is null) action = Graduate;
                else if (to == student.ClassId) action = Detain;
                else
                {
                    student.ClassId = to;
                    student.ClassName = classById[to].Name;
                    promoted++;
                    // Audited automatically as the student's "class" change, with this reason.
                    _db.Audit.SetReason(student, $"New academic year {targetYear}: promoted from {fromClass}");
                    continue;
                }
            }

            switch (action)
            {
                case Detain:
                    // Nothing about the student changes; the new year's charges for the same class are generated below.
                    detained++;
                    break;
                case Graduate:
                    student.Status = "Alumni";
                    graduated++;
                    _db.Audit.SetReason(student, $"New academic year {targetYear}: graduated from {fromClass} (Alumni)");
                    break;
                case Leave:
                    student.Status = "Left";
                    left++;
                    _db.Audit.SetReason(student, $"New academic year {targetYear}: marked Left (was in {fromClass})");
                    break;
            }
        }

        // Charge rules are per academic year: bring the current year's into the new one when asked and it has none yet.
        var targetRules = await _db.ChargeRules.AsNoTracking()
            .Where(r => r.SchoolId == school.Id && targetSpellings.Contains(r.AcademicYear))
            .ToListAsync();
        var copiedRules = new List<ChargeRule>();
        if (request.CopyChargeRules && targetRules.Count == 0)
        {
            var currentSpellings = AcademicYears.Variants(fromYear).ToList();
            var currentRules = await _db.ChargeRules.AsNoTracking()
                .Where(r => r.SchoolId == school.Id && currentSpellings.Contains(r.AcademicYear))
                .ToListAsync();
            copiedRules = currentRules.Select(r => new ChargeRule
            {
                SchoolId = r.SchoolId,
                ClassId = r.ClassId,
                ClassName = r.ClassName,
                ChargeTypeId = r.ChargeTypeId,
                ChargeTypeName = r.ChargeTypeName,
                MonthIndex = r.MonthIndex,
                Amount = r.Amount,
                Mandatory = r.Mandatory,
                Remarks = r.Remarks,
                AcademicYear = targetYear,
            }).ToList();
            _db.ChargeRules.AddRange(copiedRules);
        }

        // The new year's charges, for every student still Active (promoted or detained), skipping any month that already
        // holds a charge of the same type in the new year (e.g. added by hand before the rollover).
        var context = await _students.LoadChargeContextAsync(school.Id, targetYear);
        context = context with { Rules = targetRules.Concat(copiedRules).ToList() };
        var continuing = students.Where(s => StudentService.IsActive(s.Status)).ToList();
        var continuingIds = continuing.Select(s => s.Id).ToList();
        var newYearEnd = newYearStart.AddYears(1);
        var covered = (await _db.StudentCharges.AsNoTracking()
                .Where(c => continuingIds.Contains(c.StudentId) && c.Status == "Active" && c.DueDate >= newYearStart && c.DueDate < newYearEnd)
                .Select(c => new { c.StudentId, c.ChargeTypeId, c.DueDate })
                .ToListAsync())
            .GroupBy(c => c.StudentId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<(string, int, int)>)g.Select(c => (c.ChargeTypeId, c.DueDate.Year, c.DueDate.Month)).ToHashSet(), StringComparer.Ordinal);
        var none = new HashSet<(string, int, int)>();
        var charges = continuing.SelectMany(s => StudentService.BuildYearCharges(s, context, covered.GetValueOrDefault(s.Id) ?? none)).ToList();
        _db.StudentCharges.AddRange(charges);
        // One automatic entry per generated charge would flood the audit log (a school gets thousands); the rollover's
        // summary entry below and the history row cover them.
        _db.Audit.SkipRange(charges);

        school.CurrentAcademicYear = targetYear;
        await _db.SaveChangesAsync();

        // Written last, in a second save of the same transaction: if it fails, everything above is rolled back too.
        var runBy = string.IsNullOrWhiteSpace(scope.Username) ? "system" : scope.Username;
        var history = new AcademicYearRollover
        {
            SchoolId = school.Id,
            FromYear = fromYear,
            ToYear = targetYear,
            RunAt = DateTime.UtcNow,
            RunBy = runBy,
            PromotedCount = promoted,
            DetainedCount = detained,
            GraduatedCount = graduated,
            LeftCount = left,
            ChargesCreated = charges.Count,
            ChargeRulesCopied = copiedRules.Count,
            OldDuesCarriedForward = oldDues,
        };
        _db.AcademicYearRollovers.Add(history);
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = school.Id,
            TableName = SchoolsTable,
            RecordId = school.Id,
            Field = "current_academic_year",
            OldValue = fromYear,
            NewValue = targetYear,
            ChangedBy = runBy,
            ChangedAt = history.RunAt.ToString("o", CultureInfo.InvariantCulture),
            Reason = $"New academic year started: {promoted} promoted, {detained} detained, {graduated} graduated, {left} marked left; "
                + $"{charges.Count} charges generated, {copiedRules.Count} charge rules copied; "
                + $"{AuditTrail.Money(oldDues)} old dues carried forward",
        });

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            throw new RolloverConflictException($"Academic year {targetYear} was already started for this school.");
        }

        await transaction.CommitAsync();
        return ToDto(history);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<School?> FindSchoolAsync(string schoolId, TenantScope scope, bool track)
    {
        var query = scope.ApplySchool(_db.Schools, s => s.Id).Where(s => s.Id == schoolId);
        return track ? await query.FirstOrDefaultAsync() : await query.AsNoTracking().FirstOrDefaultAsync();
    }

    private static string TargetYearOf(School school)
        => AcademicYears.Next(school.CurrentAcademicYear)
            ?? throw new ValidationException($"The school's current academic year '{school.CurrentAcademicYear}' is not a valid year such as 2026-27. Correct it in the school settings first.");

    private static DateOnly StartOf(School school, string academicYear)
        => new(AcademicYears.StartYear(academicYear)!.Value, school.AcademicYearStartMonth is >= 1 and <= 12 ? school.AcademicYearStartMonth : 4, 1);

    private Task<List<Student>> ActiveStudentsAsync(string schoolId, bool track)
    {
        // Status is compared like StudentService.IsActive (trimmed, any case).
        var query = _db.Students.Where(s => s.SchoolId == schoolId && s.Status.Trim().ToLower() == "active");
        return (track ? query : query.AsNoTracking()).ToListAsync();
    }

    /// <summary>Per student: unpaid amount of their active charges due before <paramref name="before"/> (never negative per charge).</summary>
    private async Task<Dictionary<string, decimal>> OutstandingBeforeAsync(string schoolId, DateOnly before)
    {
        var charges = await _db.StudentCharges.AsNoTracking()
            .Where(c => c.SchoolId == schoolId && c.Status == "Active" && c.DueDate < before)
            .Select(c => new { c.Id, c.StudentId, c.Amount })
            .ToListAsync();
        var applied = await _db.Payments
            .Where(p => p.SchoolId == schoolId && p.Status == "Active")
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .Select(g => new { ChargeId = g.Key, Total = g.Sum(a => a.AmountApplied) })
            .ToDictionaryAsync(x => x.ChargeId, x => x.Total);

        return charges
            .GroupBy(c => c.StudentId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Money.Round(g.Sum(c => Math.Max(0, c.Amount - applied.GetValueOrDefault(c.Id)))), StringComparer.Ordinal);
    }

    private async Task<(int Current, int Target)> CountRulesAsync(string schoolId, string currentYear, string targetYear)
    {
        var current = AcademicYears.Variants(currentYear).ToList();
        var target = AcademicYears.Variants(targetYear).ToList();
        var years = await _db.ChargeRules.AsNoTracking()
            .Where(r => r.SchoolId == schoolId && (current.Contains(r.AcademicYear) || target.Contains(r.AcademicYear)))
            .Select(r => r.AcademicYear)
            .ToListAsync();
        return (years.Count(current.Contains), years.Count(target.Contains));
    }

    /// <summary>
    /// Every class with Active students must be mapped, to a class of the same school or to nothing (Alumni). Returns
    /// from-class id -> to-class id (null = Alumni). Another school's class is rejected exactly like an unknown one.
    /// </summary>
    private static Dictionary<string, string?> ValidateMapping(IReadOnlyList<RolloverClassMappingRequest>? mappings, IReadOnlyDictionary<string, ClassRoom> classById, IReadOnlyList<Student> students)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var mapping in mappings ?? Array.Empty<RolloverClassMappingRequest>())
        {
            var from = mapping?.FromClassId?.Trim();
            if (string.IsNullOrEmpty(from) || !classById.ContainsKey(from))
            {
                throw new ValidationException("A class in the class mapping does not exist for this school.");
            }

            var to = string.IsNullOrWhiteSpace(mapping!.ToClassId) ? null : mapping.ToClassId.Trim();
            if (to is not null && !classById.ContainsKey(to))
            {
                throw new ValidationException($"The class that {classById[from].Name} moves to does not exist for this school.");
            }

            if (!result.TryAdd(from, to))
            {
                throw new ValidationException($"{classById[from].Name} is mapped more than once.");
            }
        }

        var unmapped = students.Select(s => s.ClassId).Distinct(StringComparer.Ordinal).Where(id => !result.ContainsKey(id)).ToList();
        if (unmapped.Count > 0)
        {
            var names = unmapped.Select(id => classById.TryGetValue(id, out var c) ? c.Name : id).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
            throw new ValidationException($"Choose where the students of every class go. Not mapped: {string.Join(", ", names)}.");
        }

        return result;
    }

    /// <summary>Student id -> action. Only Active students of this school can be named (others: same 400 as an unknown id).</summary>
    private static Dictionary<string, string> ValidateOverrides(IReadOnlyList<RolloverStudentOverrideRequest>? overrides, IReadOnlyList<Student> students)
    {
        var activeIds = students.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in overrides ?? Array.Empty<RolloverStudentOverrideRequest>())
        {
            var studentId = item?.StudentId?.Trim();
            if (string.IsNullOrEmpty(studentId) || !activeIds.Contains(studentId))
            {
                throw new ValidationException("A student in the overrides is not an active student of this school.");
            }

            var action = Actions.FirstOrDefault(a => string.Equals(a, item!.Action?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (action is null)
            {
                throw new ValidationException($"Unknown action '{item!.Action}'. Use one of: {string.Join(", ", Actions)}.");
            }

            if (!result.TryAdd(studentId, action))
            {
                throw new ValidationException("A student is listed more than once in the overrides.");
            }
        }

        return result;
    }

    // ---------------------------------------------------------------- class order and default mapping

    /// <summary>
    /// Classes in promotion order: the school's sort order first; ties broken by the class name's level (Play/Pre-Nursery,
    /// Nursery, LKG, UKG, then Class 1..12 / 1st / I..XII), then by name.
    /// </summary>
    public static List<ClassRoom> OrderClasses(IEnumerable<ClassRoom> classes)
        => classes
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => LevelOf(c.Name))
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();

    /// <summary>Each class -> the next class in <see cref="OrderClasses"/> order; the last one -> null (Alumni).</summary>
    public static Dictionary<string, string?> DefaultMapping(IReadOnlyList<ClassRoom> ordered)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < ordered.Count; i++)
        {
            result[ordered[i].Id] = i + 1 < ordered.Count ? ordered[i + 1].Id : null;
        }

        return result;
    }

    private static readonly string[] Roman = { "i", "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x", "xi", "xii" };

    /// <summary>The level a class name suggests (lower = earlier), or int.MaxValue when it names none.</summary>
    public static int LevelOf(string? name)
    {
        var n = Regex.Replace(name?.Trim().ToLowerInvariant() ?? string.Empty, @"[.\-_]", " ");
        n = Regex.Replace(n, @"\s+", " ");
        if (n.Contains("play") || n.Contains("pre nur") || n.Contains("prenur") || n.Contains("pre primary")) return -4;
        if (n.Contains("nur")) return -3;
        if (n.Contains("lkg") || n.Contains("l k g") || n.Contains("lower kg") || n.Contains("junior kg") || n.Contains("jr kg")) return -2;
        if (n.Contains("ukg") || n.Contains("u k g") || n.Contains("upper kg") || n.Contains("senior kg") || n.Contains("sr kg")) return -1;

        var digits = Regex.Match(n, @"\d+");
        if (digits.Success && int.TryParse(digits.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return number;

        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = Roman.Length - 1; i >= 0; i--)
        {
            if (words.Contains(Roman[i])) return i + 1;
        }

        return int.MaxValue;
    }

    private static RolloverSummaryDto ToDto(AcademicYearRollover r) => new(
        r.Id, r.SchoolId, r.FromYear, r.ToYear, DateTime.SpecifyKind(r.RunAt, DateTimeKind.Utc), r.RunBy,
        r.PromotedCount, r.DetainedCount, r.GraduatedCount, r.LeftCount, r.ChargesCreated, r.ChargeRulesCopied, r.OldDuesCarriedForward);
}
