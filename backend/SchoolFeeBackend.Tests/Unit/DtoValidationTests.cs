using System.ComponentModel.DataAnnotations;
using SchoolFeeBackend.Dtos;

namespace SchoolFeeBackend.Tests.Unit;

/// <summary>
/// The endpoint filter (EndpointValidationExtensions) runs Validator.TryValidateObject on request records. The
/// DataAnnotations must target the generated properties ([property: ...]) or they are silently ignored.
/// </summary>
public class DtoValidationTests
{
    private static (bool IsValid, List<ValidationResult> Results) Validate(object instance)
    {
        var results = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(instance, new ValidationContext(instance), results, validateAllProperties: true);
        return (isValid, results);
    }

    private static PaymentCreateRequest Payment(decimal amount = 100, decimal concession = 0)
        => new("stu-1", amount, concession, "Cash", null, "staff");

    private static ChargeRuleCreateRequest Rule(string? classId = "cls-1", int monthIndex = 6, decimal amount = 500)
        => new(null, classId, "Class 1", "ct-exam", "Exam Fee", monthIndex, amount, true, null, "2026-27");

    [Fact]
    public void Payment_with_valid_values_passes()
        => Assert.True(Validate(Payment()).IsValid);

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    public void Payment_with_non_positive_amount_is_rejected(decimal amount)
    {
        var (isValid, results) = Validate(Payment(amount));
        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(PaymentCreateRequest.AmountReceived)));
    }

    [Fact]
    public void Payment_with_negative_concession_is_rejected()
    {
        var (isValid, results) = Validate(Payment(concession: -1));
        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(PaymentCreateRequest.ConcessionGiven)));
    }

    [Fact]
    public void Payment_without_student_is_rejected()
        => Assert.False(Validate(Payment() with { StudentId = null! }).IsValid);

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void ChargeRule_with_month_index_out_of_range_is_rejected(int monthIndex)
    {
        var (isValid, results) = Validate(Rule(monthIndex: monthIndex));
        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(ChargeRuleCreateRequest.MonthIndex)));
    }

    [Fact]
    public void ChargeRule_with_non_positive_amount_is_rejected()
        => Assert.False(Validate(Rule(amount: 0)).IsValid);

    [Fact]
    public void ChargeRule_for_all_classes_with_null_class_id_is_accepted()
        => Assert.True(Validate(Rule(classId: null)).IsValid);

    [Fact]
    public void PaymentVoid_requires_a_reason_of_at_least_five_characters()
    {
        Assert.False(Validate(new PaymentVoidRequest("oops", "admin")).IsValid);
        Assert.True(Validate(new PaymentVoidRequest("Entered twice by mistake", "admin")).IsValid);
    }

    [Theory]
    [InlineData("SuperAdmin", true)]
    [InlineData("Admin", true)]
    [InlineData("Staff", true)]
    [InlineData("Owner", false)]
    [InlineData(" SuperAdmin", false)]
    [InlineData("SuperAdminX", false)]
    public void UserCreate_role_must_be_a_known_role(string role, bool expected)
        => Assert.Equal(expected, Validate(new UserCreateRequest("new.user", role, "sch-1", "Passw0rdOk", null)).IsValid);

    [Fact]
    public void UserCreate_rejects_short_password()
        => Assert.False(Validate(new UserCreateRequest("new.user", "Staff", "sch-1", "Ab1", null)).IsValid);

    [Fact]
    public void Login_requires_username_and_password()
    {
        Assert.False(Validate(new LoginRequest(null!, null!)).IsValid);
        Assert.False(Validate(new LoginRequest("user", new string('x', 101))).IsValid);
        Assert.True(Validate(new LoginRequest("user", "secret")).IsValid);
    }

    [Fact]
    public void StudentCreate_rejects_zero_admission_number()
    {
        var request = new StudentCreateRequest(0, "Some Name", "cls-1", "Class 1", false, null, null, null, null, false, false, null, null, null, null, null, null, null, null, null, "Active", null);
        Assert.False(Validate(request).IsValid);
        Assert.True(Validate(request with { AdmissionNo = 1 }).IsValid);
    }

    [Fact]
    public void BulkMonthlyTuition_rejects_month_13()
        => Assert.False(Validate(new BulkMonthlyTuitionRequest(null, "2026-27", 13, null)).IsValid);
}
