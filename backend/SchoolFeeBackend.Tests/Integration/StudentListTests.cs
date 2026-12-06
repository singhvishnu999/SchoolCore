using System.Net;
using System.Text.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class StudentListTests
{
    private readonly ApiFactory _factory;

    public StudentListTests(ApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> GetAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/students{query}");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    private static List<string> Ids(JsonElement array) => array.EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToList();

    [Fact]
    public async Task Without_page_the_list_is_a_plain_array()
    {
        var body = await GetAsync(_factory.Staff, "");
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.True(body.GetArrayLength() >= 60);

        var admissionNos = body.EnumerateArray().Select(s => s.GetProperty("admissionNo").GetInt32()).ToList();
        Assert.Equal(admissionNos.OrderBy(n => n), admissionNos);
        // Same fields as before (the Student entity shape).
        var first = body.EnumerateArray().First();
        foreach (var field in new[] { "id", "schoolId", "admissionNo", "name", "classId", "className", "transportOpted", "transportArea", "status", "fatherName", "contactNo", "admissionFee", "birthCertificateSubmitted", "aadhaarSubmitted" })
        {
            Assert.True(first.TryGetProperty(field, out _), $"missing field {field}");
        }
    }

    [Fact]
    public async Task With_page_the_list_is_a_paged_result_in_the_same_order()
    {
        var all = Ids(await GetAsync(_factory.Admin, "?status=Active"));

        var page1 = await GetAsync(_factory.Admin, "?status=Active&page=1&pageSize=7");
        Assert.Equal(JsonValueKind.Object, page1.ValueKind);
        Assert.Equal(all.Count, page1.GetProperty("total").GetInt32());
        Assert.Equal(1, page1.GetProperty("page").GetInt32());
        Assert.Equal(7, page1.GetProperty("pageSize").GetInt32());
        Assert.Equal(all.Take(7), Ids(page1.GetProperty("items")));

        var page3 = await GetAsync(_factory.Admin, "?status=Active&page=3&pageSize=7");
        Assert.Equal(all.Skip(14).Take(7), Ids(page3.GetProperty("items")));

        var beyond = await GetAsync(_factory.Admin, "?status=Active&page=10000&pageSize=7");
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        Assert.Equal(all.Count, beyond.GetProperty("total").GetInt32());

        // Out-of-range values are normalized (page >= 1, default and maximum page sizes).
        var normalized = await GetAsync(_factory.Admin, "?page=0&pageSize=100000");
        Assert.Equal(1, normalized.GetProperty("page").GetInt32());
        Assert.Equal(200, normalized.GetProperty("pageSize").GetInt32());
        var defaults = await GetAsync(_factory.Admin, "?page=1");
        Assert.Equal(50, defaults.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task Paging_respects_class_and_search_filters()
    {
        var classId = await CreateClassAsync(_factory);
        var token = Guid.NewGuid().ToString("N")[..8];
        var created = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            created.Add((await CreateTestStudentAsync(_factory.Admin, classId, $"Pager {token} {i}")).Id);
        }

        var byClass = await GetAsync(_factory.Admin, $"?classId={classId}&page=1&pageSize=2");
        Assert.Equal(3, byClass.GetProperty("total").GetInt32());
        Assert.Equal(created.Take(2), Ids(byClass.GetProperty("items")));

        var bySearch = await GetAsync(_factory.Admin, $"?search={Uri.EscapeDataString($"Pager {token}")}&page=2&pageSize=2");
        Assert.Equal(3, bySearch.GetProperty("total").GetInt32());
        Assert.Equal(created.Skip(2), Ids(bySearch.GetProperty("items")));
    }

    [Fact]
    public async Task SuperAdmin_can_filter_by_school_but_Admin_cannot_see_another_school()
    {
        var otherSchoolId = await CreateSchoolAsync(_factory);
        var otherClassId = await CreateClassAsync(_factory, otherSchoolId);
        var (foreignStudentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, otherClassId, schoolId: otherSchoolId);

        // SuperAdmin + schoolId: only that school (array and paged forms).
        var filtered = await GetAsync(_factory.SuperAdmin, $"?schoolId={otherSchoolId}");
        Assert.Equal(new[] { foreignStudentId }, Ids(filtered));
        var filteredPage = await GetAsync(_factory.SuperAdmin, $"?schoolId={otherSchoolId}&page=1");
        Assert.Equal(1, filteredPage.GetProperty("total").GetInt32());
        Assert.Equal(new[] { foreignStudentId }, Ids(filteredPage.GetProperty("items")));

        // SuperAdmin without schoolId: every school.
        var everything = await GetAsync(_factory.SuperAdmin, "");
        Assert.Contains(foreignStudentId, Ids(everything));
        Assert.Contains(everything.EnumerateArray(), s => s.GetProperty("schoolId").GetString() == ApiFactory.SeedSchoolId);

        // Admin/Staff: their own school id (or none) lists their own school; another school's id is refused with 403.
        foreach (var client in new[] { _factory.Admin, _factory.Staff })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/students?schoolId={otherSchoolId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/students?schoolId={otherSchoolId}&page=1&pageSize=200")).StatusCode);

            var own = await GetAsync(client, $"?schoolId={ApiFactory.SeedSchoolId}");
            Assert.DoesNotContain(foreignStudentId, Ids(own));
            Assert.NotEmpty(own.EnumerateArray());
            Assert.All(own.EnumerateArray(), s => Assert.Equal(ApiFactory.SeedSchoolId, s.GetProperty("schoolId").GetString()));

            var ownPage = await GetAsync(client, "?page=1&pageSize=200");
            Assert.All(ownPage.GetProperty("items").EnumerateArray(), s => Assert.Equal(ApiFactory.SeedSchoolId, s.GetProperty("schoolId").GetString()));
        }
    }

    [Fact]
    public async Task Search_treats_like_wildcards_literally()
    {
        var token = Guid.NewGuid().ToString("N")[..6];
        var (percentId, _) = await CreateTestStudentAsync(_factory.Admin, name: $"Wc{token} 100% Kid");
        var (plainId, _) = await CreateTestStudentAsync(_factory.Admin, name: $"Wc{token} 1000 Kid");
        var (underscoreId, _) = await CreateTestStudentAsync(_factory.Admin, name: $"Wc{token} a_b");
        var (lookalikeId, _) = await CreateTestStudentAsync(_factory.Admin, name: $"Wc{token} axb");
        var (backslashId, _) = await CreateTestStudentAsync(_factory.Admin, name: $"Wc{token} c\\d");

        async Task<List<string>> Search(string term)
            => Ids(await GetAsync(_factory.Admin, $"?search={Uri.EscapeDataString(term)}"));

        // A bare % would match every student if it were passed through as a wildcard.
        var percent = await Search("%");
        Assert.Contains(percentId, percent);
        Assert.DoesNotContain(plainId, percent);
        Assert.DoesNotContain(underscoreId, percent);
        Assert.DoesNotContain(lookalikeId, percent);
        Assert.DoesNotContain(backslashId, percent);

        Assert.Equal(new[] { percentId }, await Search($"Wc{token} 100%"));
        Assert.Equal(new[] { underscoreId }, await Search($"Wc{token} a_b"));
        var underscore = await Search("_");
        Assert.Contains(underscoreId, underscore);
        Assert.DoesNotContain(lookalikeId, underscore);
        Assert.Equal(new[] { backslashId }, await Search($"Wc{token} c\\d"));

        // Ordinary, case-insensitive search still works.
        Assert.Equal(5, (await Search($"wc{token.ToUpperInvariant()}")).Count);
    }
}
