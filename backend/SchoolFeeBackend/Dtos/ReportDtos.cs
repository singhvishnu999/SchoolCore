namespace SchoolFeeBackend.Dtos;

// Reports (GET /api/reports/*). Every report names the school it covers and when it was generated (IST), so an exported
// or printed copy is self-describing. Money is always a JSON number in rupees (two decimals); business dates are
// yyyy-MM-dd.

/// <summary>The school a report covers (its letterhead).</summary>
public record ReportSchoolDto(string Id, string Name, string? Address, string CurrentAcademicYear);

/// <summary>A total with its receipt count, e.g. per payment mode or per collector.</summary>
public record ReportTotalDto(string Label, int ReceiptCount, decimal Amount);

// ------------------------------------------------------------------ 1. Daily collection (cash tally)

/// <summary>
/// One receipt. <c>CollectedAt</c> is when it was entered (IST), taken from the audit trail; null for receipts without one
/// (e.g. imported or seeded data). Voided receipts are listed (Status "Voided") but excluded from every total.
/// </summary>
public record DailyCollectionReceiptDto(
    string PaymentId,
    string ReceiptNo,
    DateOnly PaymentDate,
    DateTimeOffset? CollectedAt,
    string StudentId,
    string StudentName,
    int AdmissionNo,
    string ClassName,
    decimal AmountReceived,
    decimal ConcessionGiven,
    string Mode,
    string ReceivedBy,
    string Status);

public record DailyCollectionDayDto(DateOnly Date, int ReceiptCount, decimal Amount);

public record DailyCollectionReportDto(
    ReportSchoolDto School,
    DateOnly From,
    DateOnly To,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<DailyCollectionReceiptDto> Receipts,
    int ReceiptCount,
    decimal TotalCollected,
    decimal TotalConcession,
    int VoidedCount,
    decimal VoidedAmount,
    IReadOnlyList<ReportTotalDto> ByMode,
    IReadOnlyList<ReportTotalDto> ByCollector,
    IReadOnlyList<DailyCollectionDayDto> ByDay);

// ------------------------------------------------------------------ 2. Collection summary by month and fee head

/// <summary>
/// What active receipts settled per fee head in one month. Receipts are allocated to charges cash + concession together,
/// so the heads add up to <c>Settled</c>; <c>Collected</c> (cash) = Settled - Concession.
/// </summary>
public record CollectionSummaryRowDto(
    string Month,
    int ReceiptCount,
    decimal Tuition,
    decimal Transport,
    decimal Admission,
    decimal Other,
    decimal Settled,
    decimal Concession,
    decimal Collected);

public record CollectionSummaryReportDto(
    ReportSchoolDto School,
    DateOnly From,
    DateOnly To,
    string? AcademicYear,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<CollectionSummaryRowDto> Months,
    CollectionSummaryRowDto Totals,
    IReadOnlyList<ReportTotalDto> ByChargeType);

// ------------------------------------------------------------------ 3. Class-wise dues

/// <summary>
/// Active students of one class as of a date: charges due by then, what was settled on them (cash and concessions, by
/// receipts dated on or before that day) and what is still outstanding - the same rules as the defaulters list.
/// </summary>
public record ClassDuesRowDto(
    string ClassId,
    string ClassName,
    int StudentCount,
    int StudentsWithDues,
    decimal ChargedToDate,
    decimal Collected,
    decimal Outstanding);

public record ClassDuesReportDto(
    ReportSchoolDto School,
    DateOnly AsOf,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<ClassDuesRowDto> Classes,
    ClassDuesRowDto Totals);

// ------------------------------------------------------------------ 4. Defaulters (export)

public record DefaulterReportRowDto(
    string StudentId,
    int AdmissionNo,
    string Name,
    string? FatherName,
    string ClassId,
    string ClassName,
    string? ContactNo,
    decimal ChargedToDate,
    decimal Collected,
    decimal Outstanding,
    DateOnly? OldestDueDate);

public record DefaulterReportDto(
    ReportSchoolDto School,
    DateOnly AsOf,
    string? ClassId,
    string? ClassName,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<DefaulterReportRowDto> Students,
    decimal TotalOutstanding);

// ------------------------------------------------------------------ 5. Concessions given

public record ConcessionReportRowDto(
    string PaymentId,
    string ReceiptNo,
    DateOnly PaymentDate,
    string StudentId,
    string StudentName,
    int AdmissionNo,
    string ClassName,
    decimal AmountReceived,
    decimal Concession,
    string ApprovedBy,
    string? Remarks);

public record ConcessionReportDto(
    ReportSchoolDto School,
    DateOnly From,
    DateOnly To,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<ConcessionReportRowDto> Concessions,
    decimal TotalConcession,
    IReadOnlyList<ReportTotalDto> ByApprover);
