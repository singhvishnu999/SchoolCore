using System.Net;
using System.Net.Http.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>The executive dashboard's outstanding total and the defaulters list describe the same money.</summary>
[Collection(ApiCollection.Name)]
public class DashboardConsistencyTests
{
    private readonly ApiFactory _factory;

    public DashboardConsistencyTests(ApiFactory factory) => _factory = factory;

    private async Task<(decimal Due, decimal Balance, decimal DefaultersTotal)> ReadTotalsAsync()
    {
        var executive = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/executive"));
        var defaulters = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/defaulters"));
        return (
            executive.GetProperty("totalDue").GetDecimal(),
            executive.GetProperty("totalBalance").GetDecimal(),
            defaulters.EnumerateArray().Sum(d => d.GetProperty("balance").GetDecimal()));
    }

    [Fact]
    public async Task Student_who_left_drops_out_of_outstanding_like_the_defaulters_list()
    {
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 250, "2020-06-01");
        // The rest of the year's tuition is still generated; months after leaving keep falling due.
        await AddChargeAsync(_factory.Admin, studentId, 400, "2021-06-01");

        using (_factory.FreezeClock(DateTimeOffset.UtcNow))
        {
            var whileActive = await ReadTotalsAsync();
            Assert.Equal(whileActive.DefaultersTotal, whileActive.Balance);

            await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, "cls-nur", status: "Left")), HttpStatusCode.OK);
            var studentDue = (await GetFeeStatusAsync(_factory.Admin, studentId)).Balance;
            Assert.True(studentDue >= 650m);

            var afterLeaving = await ReadTotalsAsync();
            Assert.Equal(whileActive.DefaultersTotal - studentDue, afterLeaving.DefaultersTotal);
            Assert.Equal(afterLeaving.DefaultersTotal, afterLeaving.Balance);
            Assert.Equal(whileActive.Due - studentDue, afterLeaving.Due);
        }
    }
}
