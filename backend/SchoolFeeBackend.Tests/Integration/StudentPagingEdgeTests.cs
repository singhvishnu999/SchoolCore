using System.Net;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class StudentPagingEdgeTests
{
    private readonly ApiFactory _factory;

    public StudentPagingEdgeTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_page_far_beyond_the_end_is_empty_not_a_server_error()
    {
        // (page - 1) * pageSize overflowed int and became a negative OFFSET, which PostgreSQL rejects (500).
        var response = await _factory.Admin.GetAsync("/api/students?page=50000000&pageSize=50");

        await AssertStatusAsync(response, HttpStatusCode.OK);
        var page = await ReadJsonAsync(response);
        Assert.Equal(0, page.GetProperty("items").GetArrayLength());
        Assert.True(page.GetProperty("total").GetInt32() > 0);
        Assert.Equal(50000000, page.GetProperty("page").GetInt32());
    }
}
