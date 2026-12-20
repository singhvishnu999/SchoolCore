using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Accountant reports (daily collection, collection summary, class-wise dues, defaulters, concessions). Every report covers
/// exactly one school (<see cref="GetSchoolAsync"/>) and aggregates on the server; the frontend only renders and exports.
/// Money rules are the app's own: voided receipts never count, and dues use <see cref="FeeBalance"/> (charges due by the
/// date, settled charge by charge) like the dashboard and the defaulters list.
/// </summary>
public class ReportService
{
    /// <summary>Longest range of the receipt-by-receipt daily collection report.</summary>
    public const int MaxDailyCollectionDays = 31;

    /// <summary>Longest range of the summary reports (a leap academic year).</summary>
    public const int MaxRangeDays = 366;

    public const string TuitionHead = "Tuition";
    public const string TransportHead = "Transport";
    public const string AdmissionHead = "Admission";
    public const string OtherHead = "Other";

    private const string Active = "Active";

    private readonly SchoolFeeContext _db;
    private readonly SchoolClock _clock;

    public ReportService(SchoolFeeContext db, SchoolClock? clock = null)
    {
        _db = db;
        _clock = clock ?? SchoolClock.System;
    }

    public DateOnly Today => _clock.Today;

    /// <summary>The scope's single school, or null when the scope is not narrowed to one or the school does not exist.</summary>
    public async Task<ReportSchoolDto?> GetSchoolAsync(TenantScope scope)
    {
        if (scope.SchoolId is null) return null;
        var schoolId = scope.SchoolId;
        return await _db.Schools.AsNoTracking()
            .Where(s => s.Id == schoolId)
            .Select(s => new ReportSchoolDto(s.Id, s.Name, s.Address, s.CurrentAcademicYear))
            .SingleOrDefaultAsync();
    }

    /// <summary>First and last day of an academic year ("2026-27" or "2026-2027") for the school's start month.</summary>
    public async Task<(DateOnly From, DateOnly To)?> AcademicYearRangeAsync(string schoolId, string academicYear)
    {
        var variants = AcademicYears.Variants(academicYear);
        if (variants.Count != 2) return null;
        var startMonth = await _db.Schools.AsNoTracking().Where(s => s.Id == schoolId).Select(s => s.AcademicYearStartMonth).SingleOrDefaultAsync();
        if (startMonth is < 1 or > 12) startMonth = 4;
        var startYear = int.Parse(variants[0][..4], CultureInfo.InvariantCulture);
        var from = new DateOnly(startYear, startMonth, 1);
        return (from, from.AddMonths(12).AddDays(-1));
    }

    // ---------------------------------------------------------------------------------------------- daily collection

    public async Task<DailyCollectionReportDto> GetDailyCollectionAsync(TenantScope scope, ReportSchoolDto school, DateOnly from, DateOnly to)
    {
        var payments = await scope.ApplySchool(_db.Payments.AsNoTracking(), p => p.SchoolId)
            .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
            .OrderBy(p => p.PaymentDate).ThenBy(p => p.ReceiptNo)
            .ToListAsync();

        // When each receipt was entered: the automatic "Fee collection entry" audit row written in the payment's transaction.
        var paymentIds = payments.Select(p => p.Id).ToList();
        var createdRows = await _db.AuditLogEntries.AsNoTracking()
            .Where(a => a.TableName == AuditTrail.PaymentsTable && a.Field == "amount_received" && a.OldValue == null && paymentIds.Contains(a.RecordId))
            .Select(a => new { a.RecordId, a.ChangedAt })
            .ToListAsync();
        var createdAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var row in createdRows)
        {
            if (DateTimeOffset.TryParse(row.ChangedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant)
                && (!createdAt.TryGetValue(row.RecordId, out var existing) || instant < existing))
            {
                createdAt[row.RecordId] = instant;
            }
        }

        var receipts = payments
            .Select(p => new DailyCollectionReceiptDto(
                p.Id,
                p.ReceiptNo,
                p.PaymentDate,
                createdAt.TryGetValue(p.Id, out var at) ? at.ToOffset(SchoolClock.IndiaOffset) : null,
                p.StudentId,
                p.StudentName,
                p.AdmissionNo,
                p.ClassName,
                p.AmountReceived,
                p.ConcessionGiven,
                p.Mode,
                p.ReceivedBy,
                p.Status))
            .ToList();

        var active = payments.Where(p => p.Status == Active).ToList();
        var voided = payments.Where(p => p.Status != Active).ToList();

        var byDay = new List<DailyCollectionDayDto>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var dayPayments = active.Where(p => p.PaymentDate == day).ToList();
            byDay.Add(new DailyCollectionDayDto(day, dayPayments.Count, dayPayments.Sum(p => p.AmountReceived)));
        }

        return new DailyCollectionReportDto(
            school,
            from,
            to,
            _clock.Now,
            receipts,
            active.Count,
            active.Sum(p => p.AmountReceived),
            active.Sum(p => p.ConcessionGiven),
            voided.Count,
            voided.Sum(p => p.AmountReceived),
            TotalsBy(active, p => p.Mode),
            TotalsBy(active, p => p.ReceivedBy),
            byDay);
    }

    /// <summary>Totals per label (trimmed, case-insensitive: "cash" and "Cash " are one mode), largest amount first.</summary>
    private static List<ReportTotalDto> TotalsBy(IEnumerable<Payment> payments, Func<Payment, string?> label, Func<Payment, decimal>? amount = null)
    {
        amount ??= p => p.AmountReceived;
        return payments
            .GroupBy(p => string.IsNullOrWhiteSpace(label(p)) ? "(not recorded)" : label(p)!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ReportTotalDto(g.Key, g.Count(), g.Sum(amount)))
            .OrderByDescending(t => t.Amount)
            .ThenBy(t => t.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---------------------------------------------------------------------------------------------- collection summary

    public async Task<CollectionSummaryReportDto> GetCollectionSummaryAsync(TenantScope scope, ReportSchoolDto school, DateOnly from, DateOnly to, string? academicYear)
    {
        var payments = scope.ApplySchool(_db.Payments.AsNoTracking(), p => p.SchoolId)
            .Where(p => p.Status == Active && p.PaymentDate >= from && p.PaymentDate <= to);

        var receipts = await payments
            .Select(p => new { p.PaymentDate, p.AmountReceived, p.ConcessionGiven })
            .ToListAsync();

        // Each allocation's fee head comes from its charge's type (built-in ids), falling back to the recorded name.
        var allocations = await (
                from p in payments
                from a in p.Allocations
                join c in _db.StudentCharges on a.StudentChargeId equals c.Id into charges
                from c in charges.DefaultIfEmpty()
                select new { p.PaymentDate, a.AmountApplied, a.ChargeTypeName, ChargeTypeId = c == null ? null : c.ChargeTypeId })
            .ToListAsync();

        var months = new List<CollectionSummaryRowDto>();
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
        {
            var key = IsoDate.MonthKey(month);
            months.Add(SummaryRow(
                key,
                receipts.Where(r => IsoDate.MonthKey(r.PaymentDate) == key).Select(r => (r.AmountReceived, r.ConcessionGiven)),
                allocations.Where(a => IsoDate.MonthKey(a.PaymentDate) == key).Select(a => (FeeHead(a.ChargeTypeId, a.ChargeTypeName), a.AmountApplied))));
        }

        var totals = SummaryRow(
            "Total",
            receipts.Select(r => (r.AmountReceived, r.ConcessionGiven)),
            allocations.Select(a => (FeeHead(a.ChargeTypeId, a.ChargeTypeName), a.AmountApplied)));

        var byChargeType = allocations
            .GroupBy(a => string.IsNullOrWhiteSpace(a.ChargeTypeName) ? "(unnamed)" : a.ChargeTypeName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ReportTotalDto(g.Key, g.Count(), g.Sum(a => a.AmountApplied)))
            .OrderByDescending(t => t.Amount)
            .ThenBy(t => t.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CollectionSummaryReportDto(school, from, to, academicYear, _clock.Now, months, totals, byChargeType);
    }

    private static CollectionSummaryRowDto SummaryRow(string month, IEnumerable<(decimal Received, decimal Concession)> receipts, IEnumerable<(string Head, decimal Amount)> allocations)
    {
        var receiptList = receipts.ToList();
        var byHead = allocations.GroupBy(a => a.Head).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        var concession = receiptList.Sum(r => r.Concession);
        var collected = receiptList.Sum(r => r.Received);
        return new CollectionSummaryRowDto(
            month,
            receiptList.Count,
            byHead.GetValueOrDefault(TuitionHead),
            byHead.GetValueOrDefault(TransportHead),
            byHead.GetValueOrDefault(AdmissionHead),
            byHead.GetValueOrDefault(OtherHead),
            byHead.Values.Sum(),
            concession,
            collected);
    }

    /// <summary>Tuition / Transport / Admission (the built-in charge types) or Other.</summary>
    public static string FeeHead(string? chargeTypeId, string? chargeTypeName)
    {
        switch (chargeTypeId)
        {
            case BuiltInChargeTypes.TuitionId: return TuitionHead;
            case BuiltInChargeTypes.TransportId: return TransportHead;
            case BuiltInChargeTypes.AdmissionId: return AdmissionHead;
        }

        var name = chargeTypeName?.Trim() ?? string.Empty;
        if (name.Equals("Tuition", StringComparison.OrdinalIgnoreCase)) return TuitionHead;
        if (name.Equals("Transport", StringComparison.OrdinalIgnoreCase)) return TransportHead;
        if (name.Equals("Admission Fee", StringComparison.OrdinalIgnoreCase) || name.Equals("Admission", StringComparison.OrdinalIgnoreCase)) return AdmissionHead;
        return OtherHead;
    }

    // ---------------------------------------------------------------------------------------------- dues (class-wise, defaulters)

    private sealed record StudentDues(Student Student, decimal Charged, decimal Outstanding, DateOnly? OldestDueDate);

    /// <summary>
    /// Every active student's dues as of <paramref name="asOf"/> (optionally one class): charges due by that day, settled by
    /// active receipts dated on or before it. With asOf = today this is exactly the defaulters list's balance.
    /// </summary>
    private async Task<List<StudentDues>> StudentDuesAsync(TenantScope scope, DateOnly asOf, string? classId)
    {
        var studentsQuery = scope.ApplySchool(_db.Students.AsNoTracking(), s => s.SchoolId).Where(s => s.Status == Active);
        if (classId is not null) studentsQuery = studentsQuery.Where(s => s.ClassId == classId);
        var students = await studentsQuery.ToListAsync();

        var studentIds = studentsQuery.Select(s => s.Id);
        var charges = (await scope.ApplySchool(_db.StudentCharges.AsNoTracking(), c => c.SchoolId)
                .Where(c => c.Status == Active && c.DueDate <= asOf && studentIds.Contains(c.StudentId))
                .ToListAsync())
            .ToLookup(c => c.StudentId);

        var appliedByCharge = await scope.ApplySchool(_db.Payments.AsNoTracking(), p => p.SchoolId)
            .Where(p => p.Status == Active && p.PaymentDate <= asOf && studentIds.Contains(p.StudentId))
            .SelectMany(p => p.Allocations)
            .GroupBy(a => a.StudentChargeId)
            .Select(g => new { ChargeId = g.Key, Total = g.Sum(a => a.AmountApplied) })
            .ToDictionaryAsync(x => x.ChargeId, x => x.Total);

        return students
            .Select(student =>
            {
                var studentCharges = charges[student.Id].ToList();
                var (due, balance) = FeeBalance.DueToDate(studentCharges, appliedByCharge, asOf);
                var oldest = studentCharges
                    .Where(c => c.Amount - appliedByCharge.GetValueOrDefault(c.Id) > 0)
                    .Select(c => (DateOnly?)c.DueDate)
                    .Min();
                return new StudentDues(student, due, balance, balance > 0 ? oldest : null);
            })
            .ToList();
    }

    private async Task<List<(string Id, string Name)>> ClassesInOrderAsync(TenantScope scope)
        => (await scope.ApplySchool(_db.ClassRooms.AsNoTracking(), c => c.SchoolId)
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new { c.Id, c.Name })
                .ToListAsync())
            .Select(c => (c.Id, c.Name))
            .ToList();

    /// <summary>The class's name when it exists in the scope's school, otherwise null (another school's class: 404).</summary>
    public async Task<string?> FindClassNameAsync(TenantScope scope, string classId)
        => await scope.ApplySchool(_db.ClassRooms.AsNoTracking(), c => c.SchoolId)
            .Where(c => c.Id == classId)
            .Select(c => c.Name)
            .SingleOrDefaultAsync();

    public async Task<ClassDuesReportDto> GetClassDuesAsync(TenantScope scope, ReportSchoolDto school, DateOnly asOf)
    {
        var dues = await StudentDuesAsync(scope, asOf, classId: null);
        var classes = await ClassesInOrderAsync(scope);
        var byClass = dues.ToLookup(d => d.Student.ClassId);

        ClassDuesRowDto Row(string classId, string className, IEnumerable<StudentDues> rows)
        {
            var list = rows.ToList();
            var charged = list.Sum(d => d.Charged);
            var outstanding = list.Sum(d => d.Outstanding);
            return new ClassDuesRowDto(classId, className, list.Count, list.Count(d => d.Outstanding > 0), charged, charged - outstanding, outstanding);
        }

        var rows = classes.Select(c => Row(c.Id, c.Name, byClass[c.Id])).ToList();
        // Students whose class row no longer exists still count (under their recorded class name).
        var knownClassIds = classes.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        rows.AddRange(dues
            .Where(d => !knownClassIds.Contains(d.Student.ClassId))
            .GroupBy(d => d.Student.ClassId)
            .Select(g => Row(g.Key, g.First().Student.ClassName, g)));

        return new ClassDuesReportDto(school, asOf, _clock.Now, rows, Row(string.Empty, "Total", dues));
    }

    public async Task<DefaulterReportDto> GetDefaultersAsync(TenantScope scope, ReportSchoolDto school, DateOnly asOf, string? classId, string? className)
    {
        var dues = await StudentDuesAsync(scope, asOf, classId);
        var classOrder = (await ClassesInOrderAsync(scope)).Select((c, index) => (c.Id, index)).ToDictionary(x => x.Id, x => x.index, StringComparer.Ordinal);

        var rows = dues
            .Where(d => d.Outstanding > 0)
            .OrderBy(d => classOrder.GetValueOrDefault(d.Student.ClassId, int.MaxValue))
            .ThenBy(d => d.Student.ClassName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Student.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Student.AdmissionNo)
            .Select(d => new DefaulterReportRowDto(
                d.Student.Id,
                d.Student.AdmissionNo,
                d.Student.Name,
                d.Student.FatherName,
                d.Student.ClassId,
                d.Student.ClassName,
                d.Student.ContactNo,
                d.Charged,
                d.Charged - d.Outstanding,
                d.Outstanding,
                d.OldestDueDate))
            .ToList();

        return new DefaulterReportDto(school, asOf, classId, className, _clock.Now, rows, rows.Sum(r => r.Outstanding));
    }

    // ---------------------------------------------------------------------------------------------- concessions

    public async Task<ConcessionReportDto> GetConcessionsAsync(TenantScope scope, ReportSchoolDto school, DateOnly from, DateOnly to)
    {
        var payments = await scope.ApplySchool(_db.Payments.AsNoTracking(), p => p.SchoolId)
            .Where(p => p.Status == Active && p.ConcessionGiven > 0 && p.PaymentDate >= from && p.PaymentDate <= to)
            .OrderBy(p => p.PaymentDate).ThenBy(p => p.ReceiptNo)
            .ToListAsync();

        var rows = payments
            .Select(p => new ConcessionReportRowDto(p.Id, p.ReceiptNo, p.PaymentDate, p.StudentId, p.StudentName, p.AdmissionNo, p.ClassName, p.AmountReceived, p.ConcessionGiven, p.ReceivedBy, p.Remarks))
            .ToList();

        return new ConcessionReportDto(
            school,
            from,
            to,
            _clock.Now,
            rows,
            rows.Sum(r => r.Concession),
            TotalsBy(payments, p => p.ReceivedBy, p => p.ConcessionGiven));
    }
}
