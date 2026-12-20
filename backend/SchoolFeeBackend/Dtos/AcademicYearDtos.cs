using System.ComponentModel.DataAnnotations;

namespace SchoolFeeBackend.Dtos;

// "Start new academic year" (rollover): GET /api/academic-year/rollover/preview, POST /api/academic-year/rollover and
// GET /api/academic-year/rollovers.

/// <summary>
/// A class and where its students go by default. <c>NextClassId</c> null means the class is the school's last one: its
/// students leave as Alumni. <c>NextClassHasFeeStructure</c> false means promoted students get no tuition charges.
/// </summary>
public record RolloverClassDto(
    string ClassId,
    string ClassName,
    int SortOrder,
    int StudentCount,
    string? NextClassId,
    string? NextClassName,
    bool HasFeeStructure,
    decimal? MonthlyTuitionFee);

/// <summary>
/// An Active student and the default action (Promote, or Graduate for the last class). <c>OutstandingBalance</c> is what
/// is still unpaid on their charges due before the new year starts: it stays owed after the rollover.
/// </summary>
public record RolloverStudentDto(
    string StudentId,
    int AdmissionNo,
    string Name,
    string? FatherName,
    string ClassId,
    string ClassName,
    string? TransportArea,
    decimal OutstandingBalance,
    string DefaultAction);

/// <summary>A completed rollover (also the result of running one).</summary>
public record RolloverSummaryDto(
    string Id,
    string SchoolId,
    string FromYear,
    string ToYear,
    DateTime RunAt,
    string RunBy,
    int PromotedCount,
    int DetainedCount,
    int GraduatedCount,
    int LeftCount,
    int ChargesCreated,
    int ChargeRulesCopied,
    decimal OldDuesCarriedForward);

public record RolloverPreviewDto(
    string SchoolId,
    string SchoolName,
    string CurrentAcademicYear,
    string TargetAcademicYear,
    int AcademicYearStartMonth,
    DateOnly NewYearStartDate,
    IReadOnlyList<RolloverClassDto> Classes,
    IReadOnlyList<RolloverStudentDto> Students,
    decimal TotalOutstanding,
    int CurrentYearChargeRules,
    int TargetYearChargeRules,
    IReadOnlyList<string> Warnings);

/// <summary>Where the Active students of <c>FromClassId</c> go: <c>ToClassId</c>, or null/blank to leave as Alumni.</summary>
public record RolloverClassMappingRequest([property: Required][property: StringLength(100)] string FromClassId, [property: StringLength(100)] string? ToClassId);

/// <summary>One student's action instead of their class's mapping: Promote (follow the mapping), Detain, Leave or Graduate.</summary>
public record RolloverStudentOverrideRequest([property: Required][property: StringLength(100)] string StudentId, [property: Required][property: StringLength(20)] string Action);

/// <summary>
/// Runs the rollover. <c>ExpectedCurrentAcademicYear</c> is the year the preview was made for: when the school is no
/// longer on it (e.g. the rollover already ran), the request is refused with 409. Every class with Active students must
/// be mapped. <c>CopyChargeRules</c> copies the current year's charge rules into the new year when it has none yet.
/// </summary>
public record RolloverExecuteRequest(
    string? SchoolId,
    [property: Required][property: StringLength(20)] string ExpectedCurrentAcademicYear,
    [property: Required][property: StringLength(20)] string TargetAcademicYear,
    [property: Required] IReadOnlyList<RolloverClassMappingRequest> ClassMappings,
    IReadOnlyList<RolloverStudentOverrideRequest>? StudentOverrides,
    bool CopyChargeRules);
