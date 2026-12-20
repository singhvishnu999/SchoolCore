using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;
using System.Text.RegularExpressions;

namespace SchoolFeeBackend.Application.Services;

public class StudentService
{
    public const string TuitionChargeTypeId = "ct-tuition";
    public const string TransportChargeTypeId = "ct-transport";
    private const string StudentsTable = "students";

    private readonly SchoolFeeContext _db;
    private readonly SchoolClock _clock;

    public StudentService(SchoolFeeContext db, SchoolClock? clock = null)
    {
        _db = db;
        _clock = clock ?? SchoolClock.System;
    }

    // ---------------------------------------------------------------- queries

    public async Task<List<StudentDto>> GetStudentsAsync(string? classId, string? status, string? search, TenantScope scope)
    {
        var students = await QueryStudents(classId, status, search, scope).ToListAsync();
        return students.Select(StudentDto.From).ToList();
    }

    public async Task<PagedResult<StudentDto>> GetStudentsPageAsync(string? classId, string? status, string? search, TenantScope scope, int? page, int? pageSize)
    {
        var (p, size) = PagedResult<StudentDto>.Normalize(page, pageSize);
        var query = QueryStudents(classId, status, search, scope);
        var total = await query.CountAsync();
        // Computed in long: (page - 1) * pageSize overflowed int for huge pages and became a negative OFFSET (500).
        var offset = (long)(p - 1) * size;
        var students = offset > int.MaxValue ? new List<Student>() : await query.Skip((int)offset).Take(size).ToListAsync();
        return new PagedResult<StudentDto>(students.Select(StudentDto.From).ToList(), total, p, size);
    }

    // Ordered by admission number (the list's historical order); school and id break ties so pages are stable.
    private IQueryable<Student> QueryStudents(string? classId, string? status, string? search, TenantScope scope)
    {
        var query = scope.ApplySchool(_db.Students.AsNoTracking(), s => s.SchoolId);

        if (!string.IsNullOrWhiteSpace(classId))
        {
            query = query.Where(s => s.ClassId == classId);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(s => s.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim();
            var admissionNo = int.TryParse(normalizedSearch, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : (int?)null;
            var pattern = $"%{EscapeLikePattern(normalizedSearch)}%";
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern, LikeEscapeCharacter) || (admissionNo.HasValue && s.AdmissionNo == admissionNo.Value));
        }

        return query.OrderBy(s => s.AdmissionNo).ThenBy(s => s.SchoolId).ThenBy(s => s.Id);
    }

    private const string LikeEscapeCharacter = "\\";

    // User input is matched literally: % and _ are LIKE wildcards and \ is the escape character.
    internal static string EscapeLikePattern(string value)
        => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<Student?> GetStudentAsync(string id, TenantScope scope)
    {
        var student = await _db.Students.FindAsync(id);
        if (student is null || !scope.CanAccess(student.SchoolId))
        {
            return null;
        }

        return student;
    }

    // ---------------------------------------------------------------- validation

    /// <summary>
    /// Null when the request's date of birth / admission date are acceptable (blank, or yyyy-MM-dd; date of birth not
    /// after today in IST), otherwise the JSON field and its error. Endpoints answer it as a 400 validation problem.
    /// </summary>
    public (string Field, string Error)? ValidateDates(string? dob, string? admissionDate)
        => StudentDates.Validate(dob, admissionDate, _clock.Today);

    /// <summary>Today's business date (IST) of this service's clock.</summary>
    internal DateOnly Today => _clock.Today;

    private void EnsureValidDates(string? dob, string? admissionDate)
    {
        if (ValidateDates(dob, admissionDate) is { } error)
        {
            throw new InvalidOperationException(error.Error);
        }
    }

    // ---------------------------------------------------------------- create

    /// <param name="scope">The caller's scope, already narrowed by any explicit schoolId (see <see cref="TenantScope.TryNarrow"/>).
    /// Only an un-narrowed SuperAdmin may leave the school to be derived from the class.</param>
    public async Task<Student> CreateStudentAsync(TenantScope scope, StudentCreateRequest request, string? changedBy = null)
    {
        var schoolId = scope.SchoolId;
        if (string.IsNullOrWhiteSpace(schoolId) && scope.IsSuperAdmin && !string.IsNullOrWhiteSpace(request.ClassId))
        {
            var classroom = await _db.ClassRooms.FindAsync(request.ClassId);
            schoolId = classroom?.SchoolId;
        }

        if (string.IsNullOrWhiteSpace(schoolId))
        {
            throw new ArgumentException("SchoolId is required to create a student.", nameof(scope));
        }

        EnsureValidDates(request.Dob, request.AdmissionDate);
        var classRoom = await GetSchoolClassAsync(schoolId, request.ClassId);

        await ValidateStudentUniquenessAsync(schoolId, request.AdmissionNo, request.Name, request.FatherName, request.MotherName);

        var context = await LoadChargeContextAsync(schoolId);
        var student = BuildStudent(schoolId, classRoom, request);

        // Student, its generated charges and the audit entry are saved in a single SaveChanges call so that
        // they are committed atomically (no student without charges on partial failure).
        AddStudentWithCharges(student, request, context, changedBy, "Student created");
        await _db.SaveChangesAsync();
        return student;
    }

    internal static Student BuildStudent(string schoolId, ClassRoom classRoom, StudentCreateRequest request) => new()
    {
        SchoolId = schoolId,
        AdmissionNo = request.AdmissionNo,
        Name = request.Name,
        ClassId = classRoom.Id,
        ClassName = classRoom.Name,
        TransportOpted = request.TransportOpted,
        TransportArea = request.TransportArea,
        AdmissionFee = Money.Round(request.AdmissionFee),
        PreviousSchool = request.PreviousSchool,
        TcNumber = request.TcNumber,
        BirthCertificateSubmitted = request.BirthCertificateSubmitted,
        AadhaarSubmitted = request.AadhaarSubmitted,
        Remarks = request.Remarks,
        Dob = StudentDates.ParseOptionalIso(request.Dob),
        FatherName = request.FatherName,
        MotherName = request.MotherName,
        Gender = request.Gender,
        Address = request.Address,
        Village = request.Village,
        ContactNo = request.ContactNo,
        AdmissionDate = StudentDates.ParseOptionalIso(request.AdmissionDate),
        Status = request.Status,
    };

    /// <summary>
    /// Stages (without saving) a new student, its generated charges for the academic year and a "created" audit entry.
    /// Used by single create and by the all-or-nothing import, which saves every staged row in one transaction.
    /// </summary>
    internal List<StudentCharge> AddStudentWithCharges(Student student, StudentCreateRequest request, ChargeGenerationContext context, string? changedBy, string reason)
    {
        _db.Students.Add(student);
        var charges = BuildInitialCharges(student, request, context);
        if (charges.Count > 0)
        {
            _db.StudentCharges.AddRange(charges);
        }

        // Audited automatically on save: one "student" entry, "{reason} ({n} charges generated)", covering the charges.
        _db.Audit.SetReason(student, reason);
        return charges;
    }

    // ---------------------------------------------------------------- update

    public async Task<Student?> UpdateStudentAsync(string id, TenantScope scope, StudentUpdateRequest request, string? changedBy = null)
    {
        var student = await _db.Students.FindAsync(id);
        if (student is null || !scope.CanAccess(student.SchoolId))
        {
            return null;
        }

        EnsureValidDates(request.Dob, request.AdmissionDate);
        var classRoom = await GetSchoolClassAsync(student.SchoolId, request.ClassId);

        await ValidateStudentUniquenessAsync(student.SchoolId, request.AdmissionNo, request.Name, request.FatherName, request.MotherName, student.Id);

        var previousClassId = student.ClassId;
        var previousTransportArea = EffectiveTransportArea(student.TransportOpted, student.TransportArea);
        var wasActive = IsActive(student.Status);

        student.AdmissionNo = request.AdmissionNo;
        student.Name = request.Name;
        student.ClassId = classRoom.Id;
        student.ClassName = classRoom.Name;
        student.TransportOpted = request.TransportOpted;
        student.TransportArea = request.TransportArea;
        student.AdmissionFee = Money.Round(request.AdmissionFee);
        student.PreviousSchool = request.PreviousSchool;
        student.TcNumber = request.TcNumber;
        student.BirthCertificateSubmitted = request.BirthCertificateSubmitted;
        student.AadhaarSubmitted = request.AadhaarSubmitted;
        student.Remarks = request.Remarks;
        student.Dob = StudentDates.ParseOptionalIso(request.Dob);
        student.FatherName = request.FatherName;
        student.MotherName = request.MotherName;
        student.Gender = request.Gender;
        student.Address = request.Address;
        student.Village = request.Village;
        student.ContactNo = request.ContactNo;
        student.AdmissionDate = StudentDates.ParseOptionalIso(request.AdmissionDate);
        student.Status = request.Status;

        // Every changed field is audited automatically on save (one "Student updated" entry per field).

        // Leaving (Left/Alumni) drops the future unpaid monthly charges; returning to Active regenerates them.
        var statusChanged = wasActive != IsActive(student.Status);
        var classChanged = previousClassId != student.ClassId || statusChanged;
        var transportChanged = !string.Equals(previousTransportArea, EffectiveTransportArea(student.TransportOpted, student.TransportArea), StringComparison.Ordinal) || statusChanged;
        if (classChanged || transportChanged)
        {
            var result = await RegenerateFutureChargesAsync(student, classChanged, transportChanged);
            if (result.HasChanges)
            {
                _db.AuditLogEntries.Add(NewAudit(student.SchoolId, student.Id, "charges", result.OldSummary, result.NewSummary, changedBy,
                    "Future unpaid charges regenerated after class/transport/status change"));
            }
        }

        await _db.SaveChangesAsync();
        return student;
    }

    public sealed record ChargeRegenerationResult(int Removed, int Voided, int Added, int KeptWithPayments, string? OldSummary, string? NewSummary)
    {
        public bool HasChanges => Removed + Voided + Added > 0;
    }

    /// <summary>
    /// After a class change (tuition) or a transport opt-in/opt-out/area change (transport), replaces the student's
    /// charges of that kind in the current academic year that are still in the future (due after today, IST) and have
    /// no allocation from an active payment. Charges already due, and charges with active payments, are never touched.
    /// Replaced charges are deleted, or voided when only voided payments were ever allocated to them (keeps history).
    /// Then every future month of the year left without a charge of that kind gets one from the new fee structure /
    /// transport fee (none when the new class has no fee structure or transport is off / the area has no fee).
    /// Changes are staged on the context; the caller saves.
    /// </summary>
    private async Task<ChargeRegenerationResult> RegenerateFutureChargesAsync(Student student, bool tuition, bool transport)
    {
        var context = await LoadChargeContextAsync(student.SchoolId);
        var today = _clock.Today;
        var typeIds = new List<string>();
        if (tuition) typeIds.Add(TuitionChargeTypeId);
        if (transport) typeIds.Add(TransportChargeTypeId);

        var existing = await _db.StudentCharges
            .Where(c => c.StudentId == student.Id && c.Status == "Active" && typeIds.Contains(c.ChargeTypeId))
            .ToListAsync();

        var yearEnd = context.AcademicStart.AddYears(1);
        bool InCurrentYear(StudentCharge c)
            => c.AcademicYear == context.AcademicYear || (c.DueDate >= context.AcademicStart && c.DueDate < yearEnd);

        var futureCandidates = existing.Where(c => InCurrentYear(c) && !FeeBalance.IsDueBy(c.DueDate, today)).ToList();
        var candidateIds = futureCandidates.Select(c => c.Id).ToList();
        var allocations = await _db.PaymentAllocations
            .Where(a => candidateIds.Contains(a.StudentChargeId))
            .Join(_db.Payments, a => a.PaymentId, p => p.Id, (a, p) => new { a.StudentChargeId, p.Status })
            .ToListAsync();
        var withActivePayments = allocations.Where(a => a.Status == "Active").Select(a => a.StudentChargeId).ToHashSet();
        var withAnyPayments = allocations.Select(a => a.StudentChargeId).ToHashSet();

        var replaced = futureCandidates.Where(c => !withActivePayments.Contains(c.Id)).ToList();
        // Reported by the caller's single "charges" summary entry instead of one automatic entry per charge.
        _db.Audit.SkipRange(replaced);
        int removed = 0, voided = 0;
        foreach (var charge in replaced)
        {
            if (withAnyPayments.Contains(charge.Id))
            {
                charge.Status = "Voided";
                voided++;
            }
            else
            {
                _db.StudentCharges.Remove(charge);
                removed++;
            }
        }

        var replacedIds = replaced.Select(c => c.Id).ToHashSet();
        var coveredMonths = existing
            .Where(c => !replacedIds.Contains(c.Id))
            .Select(c => (c.ChargeTypeId, c.DueDate.Year, c.DueDate.Month))
            .ToHashSet();

        var added = new List<StudentCharge>();
        for (var index = 1; index <= 12; index++)
        {
            var due = GetDueDate(context.AcademicStart, index);
            if (FeeBalance.IsDueBy(due, today) || IsBeforeAdmissionMonth(student, due)) continue;

            if (tuition && !coveredMonths.Contains((TuitionChargeTypeId, due.Year, due.Month)))
            {
                var charge = BuildTuitionCharge(student, context, due);
                if (charge is not null) added.Add(charge);
            }

            if (transport && !coveredMonths.Contains((TransportChargeTypeId, due.Year, due.Month)))
            {
                var charge = BuildTransportCharge(student, context, due);
                if (charge is not null) added.Add(charge);
            }
        }

        if (added.Count > 0)
        {
            _db.StudentCharges.AddRange(added);
            _db.Audit.SkipRange(added);
        }

        var kept = futureCandidates.Count - replaced.Count;
        string? Summarize(IEnumerable<StudentCharge> charges)
        {
            var list = charges.ToList();
            return list.Count == 0
                ? null
                : string.Join("; ", list.GroupBy(c => c.ChargeTypeName).Select(g => $"{g.Key}: {g.Count()} x {string.Join("/", g.Select(c => c.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Distinct())}"));
        }

        var oldSummary = Summarize(replaced);
        var newSummary = Summarize(added);
        if (kept > 0)
        {
            newSummary = $"{newSummary ?? "no new charges"}; kept {kept} future charge(s) with payments";
        }

        return new ChargeRegenerationResult(removed, voided, added.Count, kept, oldSummary, newSummary);
    }

    private static string? EffectiveTransportArea(bool opted, string? area)
        => opted && !string.IsNullOrWhiteSpace(area) ? area : null;

    // ---------------------------------------------------------------- delete

    public async Task<bool> DeleteStudentAsync(string id, TenantScope scope, string? changedBy = null)
    {
        var student = await _db.Students.FindAsync(id);
        if (student is null || !scope.CanAccess(student.SchoolId))
        {
            return false;
        }

        // Never hard-delete financial records (payments/receipts and their allocations) as a side effect
        // of removing a student. Students with payment history should be marked Inactive instead.
        var hasPayments = await _db.Payments.AnyAsync(p => p.StudentId == id);
        if (hasPayments)
        {
            throw new InvalidOperationException("This student has payment records and cannot be deleted. Mark the student as Left instead.");
        }

        var charges = await _db.StudentCharges.Where(c => c.StudentId == id).ToListAsync();
        _db.StudentCharges.RemoveRange(charges);

        _db.Students.Remove(student);
        // Audited automatically: one "student" entry, "Student deleted ({n} charges removed)", covering the charges.
        await _db.SaveChangesAsync();
        return true;
    }

    // ---------------------------------------------------------------- audit

    private static AuditLogEntry NewAudit(string schoolId, string recordId, string? field, string? oldValue, string? newValue, string? changedBy, string reason) => new()
    {
        SchoolId = schoolId,
        TableName = StudentsTable,
        RecordId = recordId,
        Field = field,
        OldValue = oldValue,
        NewValue = newValue,
        ChangedBy = string.IsNullOrWhiteSpace(changedBy) ? "system" : changedBy,
        ChangedAt = DateTime.UtcNow.ToString("o"),
        Reason = reason,
    };


    // ---------------------------------------------------------------- uniqueness

    private async Task ValidateStudentUniquenessAsync(string schoolId, int admissionNo, string? name, string? fatherName, string? motherName, string? excludeStudentId = null)
    {
        var existingStudents = await _db.Students
            .Where(s => s.SchoolId == schoolId)
            .Where(s => s.Id != excludeStudentId || excludeStudentId == null)
            .ToListAsync();

        var normalizedName = NormalizeName(name);
        var normalizedFatherName = NormalizeName(fatherName);
        var normalizedMotherName = NormalizeName(motherName);

        var matchedStudent = existingStudents.FirstOrDefault(s =>
            s.AdmissionNo == admissionNo ||
            IsIdentityMatch(s, normalizedName, normalizedFatherName, normalizedMotherName));

        if (matchedStudent is null)
        {
            return;
        }

        var conflictMessages = new List<string>();
        if (matchedStudent.AdmissionNo == admissionNo)
        {
            conflictMessages.Add($"Admission number '{admissionNo}' already exists for another student.");
        }

        if (IsIdentityMatch(matchedStudent, normalizedName, normalizedFatherName, normalizedMotherName))
        {
            conflictMessages.Add($"Student identity already exists for another student.");
        }

        var message = "Student already exists: " + string.Join(" ", conflictMessages);
        var duplicateLog = new StudentDuplicateLog
        {
            SchoolId = schoolId,
            AdmissionNo = admissionNo,
            StudentName = name,
            FatherName = fatherName,
            MotherName = motherName,
            ErrorMessage = message,
        };
        _db.StudentDuplicateLogs.Add(duplicateLog);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Logging the duplicate attempt is best-effort; a failure here must not replace the
            // duplicate error or leave a failed entity tracked that breaks later saves.
            _db.Entry(duplicateLog).State = EntityState.Detached;
        }

        throw new InvalidOperationException(message);
    }

    private async Task<ClassRoom> GetSchoolClassAsync(string schoolId, string classId)
    {
        var classRoom = await _db.ClassRooms.FirstOrDefaultAsync(c => c.Id == classId && c.SchoolId == schoolId);
        if (classRoom is null)
        {
            throw new InvalidOperationException("The selected class does not exist for this school.");
        }

        return classRoom;
    }

    private static bool IsIdentityMatch(Student student, string normalizedName, string normalizedFatherName, string normalizedMotherName)
        => IdentityKey(student.Name, student.FatherName, student.MotherName) is { } key
            && key == IdentityKeyFromNormalized(normalizedName, normalizedFatherName, normalizedMotherName);

    /// <summary>
    /// Duplicate-identity key: normalized name + father's name + mother's name, or null when any of the three is blank
    /// (an incomplete identity never counts as a duplicate).
    /// </summary>
    internal static string? IdentityKey(string? name, string? fatherName, string? motherName)
        => IdentityKeyFromNormalized(NormalizeName(name), NormalizeName(fatherName), NormalizeName(motherName));

    private static string? IdentityKeyFromNormalized(string name, string fatherName, string motherName)
        => string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(fatherName) || string.IsNullOrWhiteSpace(motherName)
            ? null
            : $"{name}|{fatherName}|{motherName}";

    internal static string NormalizeName(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : Regex.Replace(value.Trim().ToLowerInvariant(), "\\s+", " ");

    // ---------------------------------------------------------------- charge generation

    /// <summary>Everything needed to generate a school's student charges, loaded once (per request or per import).</summary>
    internal sealed record ChargeGenerationContext(
        DateOnly AcademicStart,
        string AcademicYear,
        IReadOnlyDictionary<string, FeeStructure> FeeByClass,
        IReadOnlyDictionary<string, TransportFee> TransportByArea,
        IReadOnlyList<ChargeRule> Rules);

    /// <param name="academicYearOverride">Generate for this academic year instead of the school's current one (the
    /// "start new academic year" rollover generates the next year's charges before the school's year is saved).</param>
    internal async Task<ChargeGenerationContext> LoadChargeContextAsync(string schoolId, string? academicYearOverride = null)
    {
        var school = await _db.Schools.AsNoTracking().FirstOrDefaultAsync(s => s.Id == schoolId);
        var startMonth = school?.AcademicYearStartMonth is >= 1 and <= 12 ? school.AcademicYearStartMonth : 4;
        var configuredYear = string.IsNullOrWhiteSpace(academicYearOverride) ? school?.CurrentAcademicYear : academicYearOverride;
        DateOnly academicStart;
        string academicYear;
        if (!string.IsNullOrWhiteSpace(configuredYear)
            && int.TryParse(configuredYear.Split('-', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), out var startYear)
            && startYear is >= 1900 and <= 9999)
        {
            // Use the school's configured academic year so generated charges match the AcademicYear
            // used by charge rules and bulk tuition generation (e.g. "2026-2027").
            academicStart = new DateOnly(startYear, startMonth, 1);
            academicYear = configuredYear;
        }
        else
        {
            academicStart = GetAcademicYearStartDate(_clock.Today, startMonth);
            academicYear = GetAcademicYearText(academicStart);
        }

        var feeByClass = (await _db.FeeStructures.AsNoTracking().Where(f => f.SchoolId == schoolId).ToListAsync())
            .GroupBy(f => f.ClassId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // Areas are matched exactly, as the database comparison did before.
        var transportByArea = (await _db.TransportFees.AsNoTracking().Where(t => t.SchoolId == schoolId).ToListAsync())
            .GroupBy(t => t.Area, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // A rule for "2026-2027" applies to a school whose year is "2026-27" and vice versa (both spellings are accepted).
        var academicYearSpellings = AcademicYears.Variants(academicYear).ToList();
        var rules = await _db.ChargeRules.AsNoTracking()
            .Where(r => r.SchoolId == schoolId && academicYearSpellings.Contains(r.AcademicYear))
            .ToListAsync();

        return new ChargeGenerationContext(academicStart, academicYear, feeByClass, transportByArea, rules);
    }

    private List<StudentCharge> BuildInitialCharges(Student student, StudentCreateRequest request, ChargeGenerationContext context)
    {
        var charges = new List<StudentCharge>();

        // Monthly tuition/transport start with the admission month: a mid-year admission is not billed for earlier months.
        var months = Enumerable.Range(1, 12)
            .Select(index => GetDueDate(context.AcademicStart, index))
            .Where(due => !IsBeforeAdmissionMonth(student, due))
            .ToList();

        foreach (var due in months)
        {
            var charge = BuildTuitionCharge(student, context, due);
            if (charge is null) break;
            charges.Add(charge);
        }

        foreach (var due in months)
        {
            var charge = BuildTransportCharge(student, context, due);
            if (charge is null) break;
            charges.Add(charge);
        }

        var admissionFee = Money.Round(request.AdmissionFee);
        if (admissionFee is > 0)
        {
            var admissionDate = student.AdmissionDate ?? _clock.Today;
            charges.Add(NewCharge(student, context, "ct-admission", "Admission Fee", "Admission fee", admissionFee.Value, admissionDate));
        }

        foreach (var rule in context.Rules.Where(r => r.ClassId == null || r.ClassId == student.ClassId))
        {
            var due = GetDueDate(context.AcademicStart, rule.MonthIndex);
            charges.Add(NewCharge(student, context, rule.ChargeTypeId, rule.ChargeTypeName, rule.Remarks ?? rule.ChargeTypeName, Money.Round(rule.Amount), due));
        }

        return charges;
    }

    /// <summary>
    /// A continuing student's charges for the context's whole academic year, by the same rules as a new student's
    /// (<see cref="BuildInitialCharges"/>, without the admission fee): monthly tuition from the class's fee structure,
    /// monthly transport from the area's fee, and the year's charge rules for the class or all classes. A month (or rule
    /// due month) that <paramref name="covered"/> already holds a charge of the same type for is skipped, so charges
    /// added by hand before are never duplicated. Not staged on the context: the caller adds and saves them.
    /// </summary>
    internal static List<StudentCharge> BuildYearCharges(Student student, ChargeGenerationContext context, IReadOnlySet<(string ChargeTypeId, int Year, int Month)> covered)
    {
        var charges = new List<StudentCharge>();
        if (!IsActive(student.Status)) return charges;

        bool IsFree(string chargeTypeId, DateOnly due) => !covered.Contains((chargeTypeId, due.Year, due.Month));

        for (var index = 1; index <= 12; index++)
        {
            var due = GetDueDate(context.AcademicStart, index);
            if (IsBeforeAdmissionMonth(student, due)) continue;

            if (IsFree(TuitionChargeTypeId, due) && BuildTuitionCharge(student, context, due) is { } tuition) charges.Add(tuition);
            if (IsFree(TransportChargeTypeId, due) && BuildTransportCharge(student, context, due) is { } transport) charges.Add(transport);
        }

        foreach (var rule in context.Rules.Where(r => r.ClassId == null || r.ClassId == student.ClassId))
        {
            var due = GetDueDate(context.AcademicStart, rule.MonthIndex);
            if (!IsFree(rule.ChargeTypeId, due)) continue;
            charges.Add(NewCharge(student, context, rule.ChargeTypeId, rule.ChargeTypeName, rule.Remarks ?? rule.ChargeTypeName, Money.Round(rule.Amount), due));
        }

        return charges;
    }

    /// <summary>Only Active students are billed monthly tuition/transport (not Left or Alumni).</summary>
    internal static bool IsActive(string? status) => string.Equals(status?.Trim(), "Active", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the due month is before the month of the student's (readable) admission date.</summary>
    private static bool IsBeforeAdmissionMonth(Student student, DateOnly due)
        => student.AdmissionDate is { } admitted && (due.Year, due.Month).CompareTo((admitted.Year, admitted.Month)) < 0;

    private static StudentCharge? BuildTuitionCharge(Student student, ChargeGenerationContext context, DateOnly due)
        => IsActive(student.Status) && context.FeeByClass.TryGetValue(student.ClassId, out var fee)
            ? NewCharge(student, context, TuitionChargeTypeId, "Tuition", $"Tuition — {IsoDate.MonthKey(due)}", Money.Round(fee.MonthlyTuitionFee), due)
            : null;

    private static StudentCharge? BuildTransportCharge(Student student, ChargeGenerationContext context, DateOnly due)
        => IsActive(student.Status) && EffectiveTransportArea(student.TransportOpted, student.TransportArea) is { } area && context.TransportByArea.TryGetValue(area, out var fee)
            ? NewCharge(student, context, TransportChargeTypeId, "Transport", $"Transport — {fee.Area} — {IsoDate.MonthKey(due)}", Money.Round(fee.MonthlyFee), due)
            : null;

    private static StudentCharge NewCharge(Student student, ChargeGenerationContext context, string chargeTypeId, string chargeTypeName, string description, decimal amount, DateOnly due) => new()
    {
        SchoolId = student.SchoolId,
        StudentId = student.Id,
        ChargeTypeId = chargeTypeId,
        ChargeTypeName = chargeTypeName,
        Description = description,
        Amount = amount,
        DueDate = due,
        AcademicYear = context.AcademicYear,
        Status = "Active",
    };

    private static DateOnly GetAcademicYearStartDate(DateOnly today, int startMonth)
    {
        var year = today.Month < startMonth ? today.Year - 1 : today.Year;
        return new DateOnly(year, startMonth, 1);
    }

    private static string GetAcademicYearText(DateOnly academicStart)
        => $"{academicStart.Year.ToString(CultureInfo.InvariantCulture)}-{(academicStart.Year + 1) % 100:00}";

    private static DateOnly GetDueDate(DateOnly academicStart, int monthIndex, int day = 5)
    {
        var month = academicStart.AddMonths(monthIndex - 1);
        var dayInMonth = Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month));
        return new DateOnly(month.Year, month.Month, dayInMonth);
    }
}
