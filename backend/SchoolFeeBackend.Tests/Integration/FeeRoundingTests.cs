using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Amounts are rounded to 2 decimals (half away from zero) before they are validated and stored.</summary>
[Collection(ApiCollection.Name)]
public class FeeRoundingTests
{
    private readonly ApiFactory _factory;

    public FeeRoundingTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Payment_amount_and_concession_are_rounded()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 1000, "2020-01-01");

        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 100.005m, 10.004m);

        Assert.Equal(100.01m, payment.GetProperty("amountReceived").GetDecimal());
        Assert.Equal(10.00m, payment.GetProperty("concessionGiven").GetDecimal());
        Assert.Equal(110.01m, payment.GetProperty("allocations").EnumerateArray().Sum(a => a.GetProperty("amountApplied").GetDecimal()));

        var id = payment.GetProperty("id").GetString();
        var stored = await _factory.WithDbAsync(db => db.Payments.Where(p => p.Id == id).Select(p => new { p.AmountReceived, p.ConcessionGiven }).SingleAsync());
        Assert.Equal(100.01m, stored.AmountReceived);
        Assert.Equal(10.00m, stored.ConcessionGiven);
    }

    [Fact]
    public async Task Payment_that_rounds_to_zero_is_rejected()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 1000, "2020-01-01");

        var response = await PostPaymentAsync(_factory.Admin, studentId, 0.004m);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.Payments.CountAsync(p => p.StudentId == studentId)));
    }

    [Fact]
    public async Task Concession_that_rounds_to_zero_is_not_a_concession_for_staff()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 1000, "2020-01-01");

        var payment = await CreatePaymentAsync(_factory.Staff, studentId, 50, 0.004m);
        Assert.Equal(0m, payment.GetProperty("concessionGiven").GetDecimal());
    }

    [Fact]
    public async Task Student_charge_amounts_are_rounded_on_create_and_update()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var charge = await AddChargeAsync(_factory.Admin, studentId, 99.995m, "2020-01-01");
        Assert.Equal(100.00m, charge.GetProperty("amount").GetDecimal());

        var chargeId = charge.GetProperty("id").GetString();
        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 250.125m, dueDate = "2020-01-01" });
        await AssertStatusAsync(update, HttpStatusCode.OK);
        Assert.Equal(250.13m, (await ReadJsonAsync(update)).GetProperty("amount").GetDecimal());
        Assert.Equal(250.13m, await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.Id == chargeId).Select(c => c.Amount).SingleAsync()));

        var tooSmall = await _factory.Admin.PostAsJsonAsync($"/api/students/{studentId}/charges", new
        {
            chargeTypeId = "ct-books", chargeTypeName = "Books", amount = 0.004m, dueDate = "2020-01-01",
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooSmall.StatusCode);
    }

    [Fact]
    public async Task Charge_rule_amount_is_rounded()
    {
        var academicYear = $"{await AcademicStartYearAsync(_factory)}-rounding";
        var response = await _factory.Admin.PostAsJsonAsync("/api/charge-rules", new
        {
            classId = "cls-ukg", className = "UKG", chargeTypeId = "ct-uniform", chargeTypeName = "Uniform",
            monthIndex = 3, amount = 10.555m, mandatory = false, academicYear,
        });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        Assert.Equal(10.56m, (await ReadJsonAsync(response)).GetProperty("amount").GetDecimal());

        var zero = await _factory.Admin.PostAsJsonAsync("/api/charge-rules", new
        {
            classId = "cls-ukg", className = "UKG", chargeTypeId = "ct-uniform", chargeTypeName = "Uniform",
            monthIndex = 3, amount = 0.001m, mandatory = false, academicYear,
        });
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
    }

    [Fact]
    public async Task Fee_structure_and_transport_fee_are_rounded()
    {
        var classId = await CreateClassAsync(_factory);
        var fee = await CreateFeeStructureAsync(_factory.Admin, classId, 612.345m);
        Assert.Equal(612.35m, fee.GetProperty("monthlyTuitionFee").GetDecimal());

        var feeId = fee.GetProperty("id").GetString();
        var update = await _factory.Admin.PutAsJsonAsync($"/api/fee-structures/{feeId}", new { classId, className = "Test Class", monthlyTuitionFee = 700.004m });
        await AssertStatusAsync(update, HttpStatusCode.OK);
        Assert.Equal(700.00m, (await ReadJsonAsync(update)).GetProperty("monthlyTuitionFee").GetDecimal());

        var zero = await _factory.Admin.PutAsJsonAsync($"/api/fee-structures/{feeId}", new { classId, className = "Test Class", monthlyTuitionFee = 0.004m });
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);

        var transport = await _factory.Admin.PostAsJsonAsync("/api/transport-fees", new { area = $"Area {Guid.NewGuid():N}"[..16], monthlyFee = 250.125m });
        await AssertStatusAsync(transport, HttpStatusCode.Created);
        var transportJson = await ReadJsonAsync(transport);
        Assert.Equal(250.13m, transportJson.GetProperty("monthlyFee").GetDecimal());

        var transportUpdate = await _factory.Admin.PutAsJsonAsync($"/api/transport-fees/{transportJson.GetProperty("id").GetString()}", new { area = transportJson.GetProperty("area").GetString(), monthlyFee = 99.999m });
        await AssertStatusAsync(transportUpdate, HttpStatusCode.OK);
        Assert.Equal(100.00m, (await ReadJsonAsync(transportUpdate)).GetProperty("monthlyFee").GetDecimal());
    }

    [Fact]
    public async Task Generated_tuition_uses_the_rounded_fee()
    {
        var classId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, classId, 333.335m);
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin, classId);

        var tuition = await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.StudentId == studentId && c.ChargeTypeId == "ct-tuition").Select(c => c.Amount).ToListAsync());
        Assert.Equal(12, tuition.Count);
        Assert.All(tuition, amount => Assert.Equal(333.34m, amount));
    }
}
