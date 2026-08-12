using System.ComponentModel.DataAnnotations;

namespace SchoolFeeBackend.Dtos;

public record LoginRequest([Required][StringLength(100)] string Username, [Required][StringLength(100)] string Password);
public record LoginResponse(string Token, AuthUserDto User);

public record AuthUserDto(string Id, string Username, string Role, string? SchoolId, string? SchoolName);

public record UserCreateRequest([Required][StringLength(100, MinimumLength = 3)] string Username, [Required][RegularExpression("SuperAdmin|Admin|Staff")] string Role, string? SchoolId, [Required][StringLength(100, MinimumLength = 8)] string? Password, string? Remarks);
public record UserDto(string Id, string? SchoolId, string Username, string Role, bool Active, string? LastLogin, string? Remarks);
public record ActiveUserRequest(bool Active);

public record ClassRoomCreateRequest([Required][StringLength(100, MinimumLength = 2)] string Name, [Range(1, int.MaxValue)] int SortOrder, string? SchoolId);
public record ClassRoomUpdateRequest([Required][StringLength(100, MinimumLength = 2)] string Name, [Range(1, int.MaxValue)] int SortOrder);
public record SchoolCreateRequest([Required][StringLength(200, MinimumLength = 2)] string Name, string? Address, string? DirectorName, string? DirectorPhone, string? PrincipalName, string? PrincipalPhone, string? Location, [EmailAddress] string? Email, [Range(1, 12)] int AcademicYearStartMonth, [Required][StringLength(20)] string CurrentAcademicYear, [Required][StringLength(50)] string Status);
public record SchoolUpdateRequest([Required][StringLength(200, MinimumLength = 2)] string Name, string? Address, string? DirectorName, string? DirectorPhone, string? PrincipalName, string? PrincipalPhone, string? Location, [EmailAddress] string? Email, [Range(1, 12)] int AcademicYearStartMonth, [Required][StringLength(20)] string CurrentAcademicYear, [Required][StringLength(50)] string Status);
public record SchoolDto(string Id, string Name, string? Address, string? DirectorName, string? DirectorPhone, string? PrincipalName, string? PrincipalPhone, string? Location, string? Email, int AcademicYearStartMonth, string CurrentAcademicYear, string Status);

public record PaymentAllocationDto(string Id, string StudentChargeId, string ChargeTypeName, decimal AmountApplied);
public record PaymentCreateRequest([Required] string StudentId, [Range(0.01, double.MaxValue)] decimal AmountReceived, [Range(0, double.MaxValue)] decimal ConcessionGiven, [Required][StringLength(50)] string Mode, string? Remarks, [Required][StringLength(100)] string ReceivedBy);
public record PaymentVoidRequest([Required][StringLength(200, MinimumLength = 5)] string Reason, [Required][StringLength(100)] string ChangedBy);
public record PaymentDto(string Id, string SchoolId, string StudentId, string StudentName, int AdmissionNo, string ClassName, string ReceiptNo, string PaymentDate, decimal AmountReceived, decimal ConcessionGiven, string Mode, string ReceivedBy, string? Remarks, string Status, IEnumerable<PaymentAllocationDto> Allocations);

public record FeeStatusDto(string StudentId, string AcademicYear, decimal TotalDue, decimal TotalPaid, decimal Balance);
public record StudentChargeDto(string Id, string SchoolId, string StudentId, string ChargeTypeId, string ChargeTypeName, string? Date, string? Description, string? Remarks, decimal Amount, string DueDate, string AcademicYear, string Status);
public record StudentChargeCreateRequest([Required][StringLength(50)] string ChargeTypeId, [Required][StringLength(100)] string ChargeTypeName, string? Description, string? Date, string? Remarks, [Range(0.01, double.MaxValue)] decimal Amount, [Required] string DueDate, string? AcademicYear);
public record StudentChargeUpdateRequest(string? Description, string? Date, string? Remarks, [Range(0.01, double.MaxValue)] decimal Amount, [Required] string DueDate);
public record BulkMonthlyTuitionRequest(string? ClassId, [Required][StringLength(20)] string AcademicYear, [Range(1, 12)] int MonthIndex, string? SchoolId);
public record BulkMonthlyTuitionResponse(int CreatedCount, int SkippedNoFeeStructure, int SkippedAlreadyExists);
public record StudentLedgerDto(IEnumerable<StudentChargeDto> Charges, IEnumerable<PaymentDto> Payments);

public record ExecutiveDashboardDto(decimal TotalDue, decimal TotalCollected, decimal TotalBalance, int StudentCount, IEnumerable<MonthlyCollectionDto> CollectionByMonth, IEnumerable<ClassCollectionDto> CollectionByClass);
public record MonthlyCollectionDto(string Month, decimal Collected, decimal Due);
public record ClassCollectionDto(string ClassName, decimal Collected, decimal Due);
public record DefaulterDto(string StudentId, int AdmissionNo, string Name, string ClassName, string? ContactNo, decimal Balance);
public record ConcessionDto(string Id, string StudentName, int AdmissionNo, string ClassName, string PaymentDate, decimal Amount, string ApprovedBy);

public record ChargeRuleCreateRequest(string? SchoolId, [Required][StringLength(100)] string ClassId, [Required][StringLength(100)] string ClassName, [Required][StringLength(100)] string ChargeTypeId, [Required][StringLength(100)] string ChargeTypeName, [Range(1, 12)] int MonthIndex, [Range(0.01, double.MaxValue)] decimal Amount, bool Mandatory, string? Remarks, [Required][StringLength(20)] string AcademicYear);
public record ChargeRuleDto(string Id, string SchoolId, string? ClassId, string ClassName, string ChargeTypeId, string ChargeTypeName, int MonthIndex, decimal Amount, bool Mandatory, string? Remarks, string AcademicYear);
public record ChargeTypeDto(string Id, string Name, bool IsRecurringMonthly);
public record ChargeTypeCreateRequest([Required][StringLength(100)] string Name, bool IsRecurringMonthly);
public record StudentCreateRequest([Range(1, int.MaxValue)] int AdmissionNo, [Required][StringLength(200, MinimumLength = 2)] string Name, [Required][StringLength(100)] string ClassId, [Required][StringLength(100)] string ClassName, bool TransportOpted, string? TransportArea, [Range(0, double.MaxValue)] decimal? AdmissionFee, string? PreviousSchool, string? TcNumber, bool BirthCertificateSubmitted, bool AadhaarSubmitted, string? Remarks, string? Dob, string? FatherName, string? MotherName, string? Gender, string? Address, string? Village, [StringLength(20)] string? ContactNo, string? AdmissionDate, [Required][StringLength(50)] string Status, string? SchoolId);
public record StudentUpdateRequest([Range(1, int.MaxValue)] int AdmissionNo, [Required][StringLength(200, MinimumLength = 2)] string Name, [Required][StringLength(100)] string ClassId, [Required][StringLength(100)] string ClassName, bool TransportOpted, string? TransportArea, [Range(0, double.MaxValue)] decimal? AdmissionFee, string? PreviousSchool, string? TcNumber, bool BirthCertificateSubmitted, bool AadhaarSubmitted, string? Remarks, string? Dob, string? FatherName, string? MotherName, string? Gender, string? Address, string? Village, [StringLength(20)] string? ContactNo, string? AdmissionDate, [Required][StringLength(50)] string Status);
public record TransportFeeDto(string Id, string SchoolId, string Area, decimal MonthlyFee, string? Notes);
public record TransportFeeCreateRequest([Required][StringLength(200, MinimumLength = 2)] string Area, [Range(0, double.MaxValue)] decimal MonthlyFee, string? Notes, string? SchoolId);
public record TransportFeeUpdateRequest([Required][StringLength(200, MinimumLength = 2)] string Area, [Range(0, double.MaxValue)] decimal MonthlyFee, string? Notes);
public record FeeStructureDto(string Id, string SchoolId, string ClassId, string ClassName, decimal MonthlyTuitionFee, string? Notes);
public record FeeStructureCreateRequest([Required][StringLength(100)] string ClassId, [Required][StringLength(100)] string ClassName, [Range(0.01, double.MaxValue)] decimal MonthlyTuitionFee, string? Notes, string? SchoolId);
public record FeeStructureUpdateRequest([Required][StringLength(100)] string ClassId, [Required][StringLength(100)] string ClassName, [Range(0.01, double.MaxValue)] decimal MonthlyTuitionFee, string? Notes);
public record AuditLogEntryDto(string Id, string SchoolId, string TableName, string RecordId, string? Field, string? OldValue, string? NewValue, string ChangedBy, string ChangedAt, string? Reason);
