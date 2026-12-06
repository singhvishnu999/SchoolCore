using System.Net;
using System.Text.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Payment endpoints return PaymentDto, with exactly the fields of the frontend `Payment` type.</summary>
[Collection(ApiCollection.Name)]
public class PaymentResponseTests
{
    private static readonly string[] PaymentFields =
    {
        "id", "schoolId", "studentId", "studentName", "admissionNo", "className", "receiptNo", "paymentDate",
        "amountReceived", "concessionGiven", "mode", "receivedBy", "remarks", "status", "allocations",
    };

    private static readonly string[] AllocationFields = { "id", "studentChargeId", "chargeTypeName", "amountApplied" };

    private readonly ApiFactory _factory;

    public PaymentResponseTests(ApiFactory factory) => _factory = factory;

    private static void AssertPaymentShape(JsonElement payment)
    {
        Assert.Equal(PaymentFields.OrderBy(f => f), payment.EnumerateObject().Select(p => p.Name).OrderBy(f => f));
        var allocations = payment.GetProperty("allocations").EnumerateArray().ToList();
        Assert.NotEmpty(allocations);
        Assert.All(allocations, a => Assert.Equal(AllocationFields.OrderBy(f => f), a.EnumerateObject().Select(p => p.Name).OrderBy(f => f)));
    }

    [Fact]
    public async Task Create_and_get_return_the_payment_dto_shape()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 400, "2020-01-01");

        var response = await PostPaymentAsync(_factory.Admin, studentId, 150, 10);
        await AssertStatusAsync(response, HttpStatusCode.Created);
        var created = await ReadJsonAsync(response);
        AssertPaymentShape(created);

        Assert.Equal(studentId, created.GetProperty("studentId").GetString());
        Assert.Equal(ApiFactory.SeedSchoolId, created.GetProperty("schoolId").GetString());
        Assert.Equal(JsonValueKind.Number, created.GetProperty("admissionNo").ValueKind);
        Assert.Equal(150m, created.GetProperty("amountReceived").GetDecimal());
        Assert.Equal(10m, created.GetProperty("concessionGiven").GetDecimal());
        Assert.Equal("Cash", created.GetProperty("mode").GetString());
        Assert.Equal("integration test", created.GetProperty("remarks").GetString());
        Assert.Equal(ApiFactory.AdminUser, created.GetProperty("receivedBy").GetString());
        Assert.Equal(160m, created.GetProperty("allocations").EnumerateArray().Sum(a => a.GetProperty("amountApplied").GetDecimal()));

        var id = created.GetProperty("id").GetString();
        Assert.Equal($"/api/payments/{id}", response.Headers.Location?.OriginalString);

        var getResponse = await _factory.Staff.GetAsync($"/api/payments/{id}");
        await AssertStatusAsync(getResponse, HttpStatusCode.OK);
        var fetched = await ReadJsonAsync(getResponse);
        AssertPaymentShape(fetched);
        foreach (var field in new[] { "id", "receiptNo", "paymentDate", "studentName", "className", "status", "receivedBy" })
        {
            Assert.Equal(created.GetProperty(field).GetString(), fetched.GetProperty(field).GetString());
        }

        Assert.Equal(created.GetProperty("amountReceived").GetDecimal(), fetched.GetProperty("amountReceived").GetDecimal());
        Assert.Equal(created.GetProperty("allocations").GetArrayLength(), fetched.GetProperty("allocations").GetArrayLength());
    }
}
