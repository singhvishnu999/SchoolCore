using System.ComponentModel.DataAnnotations;

namespace SchoolFeeBackend.Dtos;

public record LoginRequest([property: Required][property: StringLength(100)] string Username, [property: Required][property: StringLength(100)] string Password);
public record LoginResponse(string Token, AuthUserDto User);

public record AuthUserDto(string Id, string Username, string Role, string? SchoolId, string? SchoolName, string? CurrentAcademicYear);
public record ChangePasswordRequest([property: Required][property: StringLength(100)] string CurrentPassword, [property: Required][property: StringLength(100)] string NewPassword);
public record ResetPasswordRequest([property: Required][property: StringLength(100)] string NewPassword);

public record UserCreateRequest([property: Required][property: StringLength(100, MinimumLength = 3)] string Username, [property: Required][property: RegularExpression("SuperAdmin|Admin|Staff")] string Role, string? SchoolId, [property: Required][property: StringLength(100, MinimumLength = 8)] string? Password, string? Remarks);
// Role membership ("SuperAdmin" | "Admin" | "Staff", trimmed, case-sensitive) is checked by UserService rather than a
// RegularExpression attribute so that an unknown role is reported under the "role" key of the API contract.
public record UserUpdateRequest([property: Required][property: StringLength(50)] string Role, [property: StringLength(100)] string? SchoolId, [property: StringLength(500)] string? Remarks);
public record UserDto(string Id, string? SchoolId, string Username, string Role, bool Active, string? LastLogin, string? Remarks);
public record ActiveUserRequest(bool Active);

public record ClassRoomCreateRequest([property: Required][property: StringLength(100, MinimumLength = 2)] string Name, [property: Range(1, int.MaxValue)] int SortOrder, string? SchoolId);
public record ClassRoomUpdateRequest([property: Required][property: StringLength(100, MinimumLength = 2)] string Name, [property: Range(1, int.MaxValue)] int SortOrder);
public record SchoolCreateRequest([property: Required][property: StringLength(200, MinimumLength = 2)] string Name, string? Address, string? DirectorName, string? DirectorPhone, string? PrincipalName, string? PrincipalPhone, string? Location, string? Email, [property: Range(1, 12)] int AcademicYearStartMonth, [property: Required][property: StringLength(20)] string CurrentAcademicYear, [property: Required][property: StringLength(50)] string Status, string? ReceiptPrefix = null);
public record SchoolUpdateRequest([property: Required][property: StringLength(200, MinimumLength = 2)] string Name, string? Address, string? DirectorName, string? DirectorPhone, string? PrincipalName, string? PrincipalPhone, string? Location, string? Email, [property: Range(1, 12)] int AcademicYearStartMonth, [property: Required][property: StringLength(20)] string CurrentAcademicYear, [property: Required][property: StringLength(50)] string Status, string? ReceiptPrefix = null);
public record SchoolDto(string Id, string Name, string? Address, string? DirectorName, string? DirectorPhone, string? PrincipalName, string? PrincipalPhone, string? Location, string? Email, int AcademicYearStartMonth, string CurrentAcademicYear, string Status, string ReceiptPrefix);

public record PaymentAllocationDto(string Id, string StudentChargeId, string ChargeTypeName, decimal AmountApplied);
public record PaymentCreateRequest([property: Required] string StudentId, [property: Range(0.01, double.MaxValue)] decimal AmountReceived, [property: Range(0, double.MaxValue)] decimal ConcessionGiven, [property: Required][property: StringLength(50)] string Mode, string? Remarks, [property: StringLength(100)] string ReceivedBy);
public record PaymentVoidRequest([property: Required][property: StringLength(200, MinimumLength = 5)] string Reason, [property: StringLength(100)] string ChangedBy);
public record PaymentDto(string Id, string SchoolId, string StudentId, string StudentName, int AdmissionNo, string ClassName, string ReceiptNo, DateOnly PaymentDate, decimal AmountReceived, decimal ConcessionGiven, string Mode, string ReceivedBy, string? Remarks, string Status, IEnumerable<PaymentAllocationDto> Allocations);

public record FeeStatusDto(string StudentId, string AcademicYear, decimal TotalDue, decimal TotalPaid, decimal Balance);
public record StudentChargeDto(string Id, string SchoolId, string StudentId, string ChargeTypeId, string ChargeTypeName, DateOnly? Date, string? Description, string? Remarks, decimal Amount, DateOnly DueDate, string AcademicYear, string Status);
public record StudentChargeCreateRequest([property: Required][property: StringLength(50)] string ChargeTypeId, [property: Required][property: StringLength(100)] string ChargeTypeName, string? Description, string? Date, string? Remarks, [property: Range(0.01, double.MaxValue)] decimal Amount, [property: Required] string DueDate, string? AcademicYear);
public record StudentChargeUpdateRequest(string? Description, string? Date, string? Remarks, [property: Range(0.01, double.MaxValue)] decimal Amount, [property: Required] string DueDate);
public record BulkMonthlyTuitionRequest(string? ClassId, [property: Required][property: StringLength(20)] string AcademicYear, [property: Range(1, 12)] int MonthIndex, string? SchoolId);
public record BulkMonthlyTuitionResponse(int CreatedCount, int SkippedNoFeeStructure, int SkippedAlreadyExists);
public record StudentLedgerDto(IEnumerable<StudentChargeDto> Charges, IEnumerable<PaymentDto> Payments);

public record ExecutiveDashboardDto(decimal TotalDue, decimal TotalCollected, decimal TotalBalance, int StudentCount, IEnumerable<MonthlyCollectionDto> CollectionByMonth, IEnumerable<ClassCollectionDto> CollectionByClass);
public record MonthlyCollectionDto(string Month, decimal Collected, decimal Due);
public record ClassCollectionDto(string ClassName, decimal Collected, decimal Due);
public record DefaulterDto(string StudentId, int AdmissionNo, string Name, string ClassName, string? ContactNo, decimal Balance, string SchoolId, string? FatherName);

/// <summary>POST /api/students/{id}/reminders: records that a fee reminder was sent ("WhatsApp" or a printed "Letter").</summary>
public record ReminderLogRequest([property: Required][property: RegularExpression("WhatsApp|Letter")] string Channel);
/// <summary>The recorded reminder: the student's due-to-date balance as on <see cref="AsOf"/> (today, IST) and who sent it.</summary>
public record ReminderLogDto(string StudentId, string Channel, decimal Balance, DateOnly AsOf, string SentBy, string SentAt);
public record ConcessionDto(string Id, string StudentName, int AdmissionNo, string ClassName, DateOnly PaymentDate, decimal Amount, string ApprovedBy);

public record ChargeRuleCreateRequest(string? SchoolId, [property: StringLength(100)] string? ClassId, [property: Required][property: StringLength(100)] string ClassName, [property: Required][property: StringLength(100)] string ChargeTypeId, [property: Required][property: StringLength(100)] string ChargeTypeName, [property: Range(1, 12)] int MonthIndex, [property: Range(0.01, double.MaxValue)] decimal Amount, bool Mandatory, string? Remarks, [property: Required][property: StringLength(20)] string AcademicYear);
public record ChargeRuleDto(string Id, string SchoolId, string? ClassId, string ClassName, string ChargeTypeId, string ChargeTypeName, int MonthIndex, decimal Amount, bool Mandatory, string? Remarks, string AcademicYear);
public record ChargeTypeDto(string Id, string Name, bool IsRecurringMonthly);
public record ChargeTypeCreateRequest([property: Required][property: StringLength(100)] string Name, bool IsRecurringMonthly);
public record StudentCreateRequest([property: Range(1, int.MaxValue)] int AdmissionNo, [property: Required][property: StringLength(200, MinimumLength = 2)] string Name, [property: Required][property: StringLength(100)] string ClassId, [property: Required][property: StringLength(100)] string ClassName, bool TransportOpted, string? TransportArea, [property: Range(0, double.MaxValue)] decimal? AdmissionFee, string? PreviousSchool, string? TcNumber, bool BirthCertificateSubmitted, bool AadhaarSubmitted, string? Remarks, string? Dob, string? FatherName, string? MotherName, string? Gender, string? Address, string? Village, [property: StringLength(20)] string? ContactNo, string? AdmissionDate, [property: Required][property: StringLength(50)] string Status, string? SchoolId);
public record StudentUpdateRequest([property: Range(1, int.MaxValue)] int AdmissionNo, [property: Required][property: StringLength(200, MinimumLength = 2)] string Name, [property: Required][property: StringLength(100)] string ClassId, [property: Required][property: StringLength(100)] string ClassName, bool TransportOpted, string? TransportArea, [property: Range(0, double.MaxValue)] decimal? AdmissionFee, string? PreviousSchool, string? TcNumber, bool BirthCertificateSubmitted, bool AadhaarSubmitted, string? Remarks, string? Dob, string? FatherName, string? MotherName, string? Gender, string? Address, string? Village, [property: StringLength(20)] string? ContactNo, string? AdmissionDate, [property: Required][property: StringLength(50)] string Status);
public record TransportFeeDto(string Id, string SchoolId, string Area, decimal MonthlyFee, string? Notes);
public record TransportFeeCreateRequest([property: Required][property: StringLength(200, MinimumLength = 2)] string Area, [property: Range(0, double.MaxValue)] decimal MonthlyFee, string? Notes, string? SchoolId);
public record TransportFeeUpdateRequest([property: Required][property: StringLength(200, MinimumLength = 2)] string Area, [property: Range(0, double.MaxValue)] decimal MonthlyFee, string? Notes);
public record FeeStructureDto(string Id, string SchoolId, string ClassId, string ClassName, decimal MonthlyTuitionFee, string? Notes);
public record FeeStructureCreateRequest([property: Required][property: StringLength(100)] string ClassId, [property: Required][property: StringLength(100)] string ClassName, [property: Range(0.01, double.MaxValue)] decimal MonthlyTuitionFee, string? Notes, string? SchoolId);
public record FeeStructureUpdateRequest([property: Required][property: StringLength(100)] string ClassId, [property: Required][property: StringLength(100)] string ClassName, [property: Range(0.01, double.MaxValue)] decimal MonthlyTuitionFee, string? Notes);
public record AuditLogEntryDto(string Id, string SchoolId, string TableName, string RecordId, string? Field, string? OldValue, string? NewValue, string ChangedBy, string ChangedAt, string? Reason);
