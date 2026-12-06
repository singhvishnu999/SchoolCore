using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>A charge that any payment (active or voided) was allocated to is payment history and cannot be deleted.</summary>
[Collection(ApiCollection.Name)]
public class ChargeDeleteTests
{
    private readonly ApiFactory _factory;

    public ChargeDeleteTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Charge_allocated_only_to_a_voided_payment_cannot_be_deleted()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var charge = await AddChargeAsync(_factory.Admin, studentId, 300, "2000-01-01"); // oldest, so it gets the allocation
        var chargeId = charge.GetProperty("id").GetString();
        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 100);
        Assert.Contains(payment.GetProperty("allocations").EnumerateArray(), a => a.GetProperty("studentChargeId").GetString() == chargeId);
        var paymentId = payment.GetProperty("id").GetString();
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Voided for the test", changedBy = "x" }), HttpStatusCode.NoContent);

        var response = await _factory.Admin.DeleteAsync($"/api/students/{studentId}/charges/{chargeId}");

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains("payment history", await response.Content.ReadAsStringAsync());
        Assert.True(await _factory.WithDbAsync(db => db.StudentCharges.AnyAsync(c => c.Id == chargeId)));
    }

    [Fact]
    public async Task Charge_with_an_active_payment_cannot_be_deleted()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var chargeId = (await AddChargeAsync(_factory.Admin, studentId, 300, "2000-01-01")).GetProperty("id").GetString();
        await CreatePaymentAsync(_factory.Admin, studentId, 100);

        var response = await _factory.Admin.DeleteAsync($"/api/students/{studentId}/charges/{chargeId}");

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        Assert.True(await _factory.WithDbAsync(db => db.StudentCharges.AnyAsync(c => c.Id == chargeId)));
    }

    [Fact]
    public async Task Charge_without_payments_can_be_deleted()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var chargeId = (await AddChargeAsync(_factory.Admin, studentId, 300, "2000-01-01")).GetProperty("id").GetString();

        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/students/{studentId}/charges/{chargeId}"), HttpStatusCode.NoContent);
        Assert.False(await _factory.WithDbAsync(db => db.StudentCharges.AnyAsync(c => c.Id == chargeId)));
    }
}
