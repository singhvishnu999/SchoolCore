using System.Net;
using System.Net.Http.Json;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

public partial class OpenApiContractTests
{
    [Fact]
    public async Task Recorded_reminder_matches_its_documented_schema()
    {
        var document = await GetDocumentAsync();
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 300.75m, "2020-01-01");

        var response = await _factory.Staff.PostAsJsonAsync($"/api/students/{studentId}/reminders", new { channel = "WhatsApp" });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        AssertMatches(document, "/api/students/{id}/reminders", "post", "201", await ReadJsonAsync(response));
    }
}
