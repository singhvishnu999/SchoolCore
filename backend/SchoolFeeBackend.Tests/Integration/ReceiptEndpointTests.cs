using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>GET /api/payments/{id}/receipt: everything a printed receipt shows, strictly within the caller's school.</summary>
[Collection(ApiCollection.Name)]
public class ReceiptEndpointTests
{
    private static readonly string[] ReceiptFields = { "payment", "school", "fatherName", "items", "balanceDue", "balanceAsOf" };
    private static readonly string[] SchoolFields = { "id", "name", "address", "location", "phone", "email" };
    private static readonly string[] ItemFields = { "studentChargeId", "chargeTypeName", "description", "dueDate", "amountApplied" };

    private readonly ApiFactory _factory;

    public ReceiptEndpointTests(ApiFactory factory) => _factory = factory;

    private static void AssertShape(JsonElement element, string[] fields)
        => Assert.Equal(fields.OrderBy(f => f), element.EnumerateObject().Select(p => p.Name).OrderBy(f => f));

    [Fact]
    public async Task Receipt_has_payment_school_father_items_and_balance_after_the_payment()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var oldCharge = await AddChargeAsync(_factory.Admin, studentId, 1000, "2020-01-01");
        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 600.5m);
        var paymentId = payment.GetProperty("id").GetString()!;

        var response = await _factory.Staff.GetAsync($"/api/payments/{paymentId}/receipt");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var receipt = await ReadJsonAsync(response);

        AssertShape(receipt, ReceiptFields);
        AssertShape(receipt.GetProperty("school"), SchoolFields);
        Assert.Equal(paymentId, receipt.GetProperty("payment").GetProperty("id").GetString());
        Assert.Equal(payment.GetProperty("receiptNo").GetString(), receipt.GetProperty("payment").GetProperty("receiptNo").GetString());
        Assert.Equal(600.5m, receipt.GetProperty("payment").GetProperty("amountReceived").GetDecimal());

        var school = receipt.GetProperty("school");
        Assert.Equal(ApiFactory.SeedSchoolId, school.GetProperty("id").GetString());
        Assert.False(string.IsNullOrWhiteSpace(school.GetProperty("name").GetString()));

        var admissionNo = (await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/students/{studentId}"))).GetProperty("admissionNo").GetInt32();
        Assert.Equal($"Test Father {admissionNo}", receipt.GetProperty("fatherName").GetString());

        // FIFO: the 2020 charge is the oldest, so it takes the whole payment.
        var item = Assert.Single(receipt.GetProperty("items").EnumerateArray());
        AssertShape(item, ItemFields);
        Assert.Equal(oldCharge.GetProperty("id").GetString(), item.GetProperty("studentChargeId").GetString());
        Assert.Equal("Books", item.GetProperty("chargeTypeName").GetString());
        Assert.Equal("Test charge due 2020-01-01", item.GetProperty("description").GetString());
        Assert.Equal("2020-01-01", item.GetProperty("dueDate").GetString());
        Assert.Equal(600.5m, item.GetProperty("amountApplied").GetDecimal());

        // The balance is the same due-to-date balance fee-status reports, as on today's IST date.
        var feeStatus = await GetFeeStatusAsync(_factory.Admin, studentId);
        Assert.Equal(feeStatus.Balance, receipt.GetProperty("balanceDue").GetDecimal());
        Assert.Equal(Today(), receipt.GetProperty("balanceAsOf").GetString());
    }

    [Fact]
    public async Task Receipt_of_a_voided_payment_says_voided()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 500, "2020-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.Admin, studentId, 200)).GetProperty("id").GetString()!;
        var voidResponse = await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Wrong student", changedBy = "x" });
        await AssertStatusAsync(voidResponse, HttpStatusCode.NoContent);

        var receipt = await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/payments/{paymentId}/receipt"));

        Assert.Equal("Voided", receipt.GetProperty("payment").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Receipt_uses_the_payments_own_school_letterhead()
    {
        var createSchool = await _factory.SuperAdmin.PostAsJsonAsync("/api/schools", new
        {
            name = $"Letterhead {Guid.NewGuid():N}"[..24],
            address = "Station Road, Sasaram",
            principalPhone = "9876543210",
            email = "office@example.test",
            academicYearStartMonth = 4,
            currentAcademicYear = "2026-27",
            status = "Active",
            receiptPrefix = UniqueReceiptPrefix(),
        });
        await AssertStatusAsync(createSchool, HttpStatusCode.Created);
        var school = await ReadJsonAsync(createSchool);
        var schoolId = school.GetProperty("id").GetString()!;
        var classId = await CreateClassAsync(_factory, schoolId);
        var (studentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, schoolId: schoolId);
        await AddChargeAsync(_factory.SuperAdmin, studentId, 300, "2020-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.SuperAdmin, studentId, 300)).GetProperty("id").GetString()!;

        var receipt = await ReadJsonAsync(await _factory.SuperAdmin.GetAsync($"/api/payments/{paymentId}/receipt"));

        var letterhead = receipt.GetProperty("school");
        Assert.Equal(schoolId, letterhead.GetProperty("id").GetString());
        Assert.Equal(school.GetProperty("name").GetString(), letterhead.GetProperty("name").GetString());
        Assert.Equal("Station Road, Sasaram", letterhead.GetProperty("address").GetString());
        Assert.Equal("9876543210", letterhead.GetProperty("phone").GetString());
        Assert.Equal(0m, receipt.GetProperty("balanceDue").GetDecimal());
    }

    [Fact]
    public async Task Receipt_of_another_school_is_404_for_Admin_and_Staff()
    {
        var schoolId = await CreateSchoolAsync(_factory);
        var classId = await CreateClassAsync(_factory, schoolId);
        var (studentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, schoolId: schoolId);
        await AddChargeAsync(_factory.SuperAdmin, studentId, 300, "2020-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.SuperAdmin, studentId, 100)).GetProperty("id").GetString()!;

        foreach (var client in new[] { _factory.Admin, _factory.Staff })
        {
            var response = await client.GetAsync($"/api/payments/{paymentId}/receipt");
            await AssertStatusAsync(response, HttpStatusCode.NotFound);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(studentId, body);
        }

        await AssertStatusAsync(await _factory.SuperAdmin.GetAsync($"/api/payments/{paymentId}/receipt"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_receipt_is_404_and_anonymous_is_401()
    {
        await AssertStatusAsync(await _factory.Admin.GetAsync($"/api/payments/{Guid.NewGuid()}/receipt"), HttpStatusCode.NotFound);

        using var anonymous = _factory.CreateAnonymousClient();
        await AssertStatusAsync(await anonymous.GetAsync($"/api/payments/{Guid.NewGuid()}/receipt"), HttpStatusCode.Unauthorized);
    }
}
