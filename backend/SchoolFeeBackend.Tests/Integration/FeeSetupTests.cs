using System.Net;
using System.Net.Http.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class FeeSetupTests
{
    private readonly ApiFactory _factory;

    public FeeSetupTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_school_cannot_have_two_transport_fees_for_one_area()
    {
        // Transport charges look the fee up by area: two fees for one area would make the amount arbitrary.
        var area = $"Route {Guid.NewGuid():N}"[..20];
        var first = await _factory.Admin.PostAsJsonAsync("/api/transport-fees", new { area, monthlyFee = 300 });
        await AssertStatusAsync(first, HttpStatusCode.Created);
        var firstId = (await ReadJsonAsync(first)).GetProperty("id").GetString();

        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync("/api/transport-fees", new { area, monthlyFee = 500 }), HttpStatusCode.BadRequest);

        var otherArea = $"Route {Guid.NewGuid():N}"[..20];
        var other = await _factory.Admin.PostAsJsonAsync("/api/transport-fees", new { area = otherArea, monthlyFee = 200 });
        await AssertStatusAsync(other, HttpStatusCode.Created);
        var otherId = (await ReadJsonAsync(other)).GetProperty("id").GetString();
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/transport-fees/{otherId}", new { area, monthlyFee = 200 }), HttpStatusCode.BadRequest);

        // Saving a fee under its own area is fine.
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/transport-fees/{firstId}", new { area, monthlyFee = 350 }), HttpStatusCode.OK);

        var fees = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/transport-fees"));
        var matching = fees.EnumerateArray().Where(f => f.GetProperty("area").GetString() == area).ToList();
        Assert.Equal(350m, Assert.Single(matching).GetProperty("monthlyFee").GetDecimal());
    }
}
