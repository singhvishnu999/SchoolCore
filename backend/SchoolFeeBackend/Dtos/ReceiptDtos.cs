namespace SchoolFeeBackend.Dtos;

/// <summary>Letterhead of the school a receipt belongs to (always the payment's own school).</summary>
public record ReceiptSchoolDto(string Id, string Name, string? Address, string? Location, string? Phone, string? Email);

/// <summary>One allocation of the payment, with the charge it settled (description and due date say which month/item).</summary>
public record ReceiptItemDto(string StudentChargeId, string ChargeTypeName, string? Description, DateOnly? DueDate, decimal AmountApplied);

/// <summary>
/// Everything a printed receipt needs in one call (GET /api/payments/{id}/receipt).
/// <see cref="BalanceDue"/> is the student's due-to-date balance as on <see cref="BalanceAsOf"/> (today, IST), i.e. after
/// this payment when printed on the day; null when the student no longer exists.
/// </summary>
public record ReceiptDto(
    PaymentDto Payment,
    ReceiptSchoolDto School,
    string? FatherName,
    IEnumerable<ReceiptItemDto> Items,
    decimal? BalanceDue,
    DateOnly BalanceAsOf);
