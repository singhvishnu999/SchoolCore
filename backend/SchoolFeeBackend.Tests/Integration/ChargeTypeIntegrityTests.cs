using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class ChargeTypeIntegrityTests
{
    private readonly ApiFactory _factory;

    public ChargeTypeIntegrityTests(ApiFactory factory) => _factory = factory;

    private async Task<(string Id, string Name)> CreateChargeTypeAsync()
    {
        var name = $"Type {Guid.NewGuid():N}"[..20];
        var response = await _factory.SuperAdmin.PostAsJsonAsync("/api/charge-types", new { name, isRecurringMonthly = false });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return ((await ReadJsonAsync(response)).GetProperty("id").GetString()!, name);
    }

    private Task<bool> ChargeTypeExistsAsync(string id) => _factory.WithDbAsync(db => db.ChargeTypes.AnyAsync(t => t.Id == id));

    [Fact]
    public async Task Charge_type_used_by_a_student_charge_cannot_be_deleted()
    {
        var (typeId, typeName) = await CreateChargeTypeAsync();
        var studentId = await CreateStudentAsync(_factory.Admin);
        var charge = await _factory.Admin.PostAsJsonAsync($"/api/students/{studentId}/charges", new
        {
            chargeTypeId = typeId, chargeTypeName = typeName, amount = 75, dueDate = "2020-01-01",
        });
        await AssertStatusAsync(charge, HttpStatusCode.Created);

        var response = await _factory.SuperAdmin.DeleteAsync($"/api/charge-types/{typeId}");

        await AssertStatusAsync(response, HttpStatusCode.Conflict);
        var message = (await ReadJsonAsync(response)).GetProperty("message").GetString();
        Assert.Contains("student charges", message);
        Assert.True(await ChargeTypeExistsAsync(typeId));
    }

    [Fact]
    public async Task Charge_type_used_by_a_charge_rule_cannot_be_deleted()
    {
        var (typeId, typeName) = await CreateChargeTypeAsync();
        var rule = await _factory.Admin.PostAsJsonAsync("/api/charge-rules", new
        {
            classId = "cls-ukg", className = "UKG", chargeTypeId = typeId, chargeTypeName = typeName,
            monthIndex = 4, amount = 40, mandatory = false, academicYear = "1999-00",
        });
        await AssertStatusAsync(rule, HttpStatusCode.Created);

        var response = await _factory.SuperAdmin.DeleteAsync($"/api/charge-types/{typeId}");

        await AssertStatusAsync(response, HttpStatusCode.Conflict);
        Assert.Contains("charge rules", (await ReadJsonAsync(response)).GetProperty("message").GetString());
        Assert.True(await ChargeTypeExistsAsync(typeId));
    }

    [Fact]
    public async Task Seeded_tuition_type_in_use_cannot_be_deleted()
    {
        var response = await _factory.SuperAdmin.DeleteAsync("/api/charge-types/ct-tuition");
        await AssertStatusAsync(response, HttpStatusCode.Conflict);
        Assert.True(await ChargeTypeExistsAsync("ct-tuition"));
    }

    [Fact]
    public async Task Unused_charge_type_can_be_deleted()
    {
        var (typeId, _) = await CreateChargeTypeAsync();
        await AssertStatusAsync(await _factory.SuperAdmin.DeleteAsync($"/api/charge-types/{typeId}"), HttpStatusCode.NoContent);
        Assert.False(await ChargeTypeExistsAsync(typeId));
    }
}
