using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// The OpenAPI document is the frontend's contract (frontend/openapi.json -> generated TypeScript types). These tests
/// check that what the API really sends matches it: exactly the documented properties (camelCase), every required
/// property present, null only where the schema is nullable, dates as yyyy-MM-dd, numbers for money, enum values.
/// </summary>
[Collection(ApiCollection.Name)]
public partial class OpenApiContractTests
{
    private readonly ApiFactory _factory;

    public OpenApiContractTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Every_endpoint_has_a_unique_operation_id_and_a_documented_success_response()
    {
        var document = await GetDocumentAsync();
        var operationIds = new List<string>();
        foreach (var (path, pathItem) in document["paths"]!.AsObject())
        {
            foreach (var (method, operation) in pathItem!.AsObject())
            {
                var operationId = operation!["operationId"]?.GetValue<string>();
                Assert.False(string.IsNullOrWhiteSpace(operationId), $"{method.ToUpperInvariant()} {path} has no operationId (.WithName)");
                operationIds.Add(operationId!);
                var responses = operation["responses"]!.AsObject().Select(r => r.Key).ToList();
                Assert.True(responses.Any(code => code is "200" or "201" or "204"), $"{operationId} documents no success response (.Produces)");
            }
        }

        Assert.Equal(operationIds.Count, operationIds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Responses_match_their_documented_schemas()
    {
        var document = await GetDocumentAsync();
        var admin = _factory.Admin;
        var superAdmin = _factory.SuperAdmin;

        var studentId = await CreateStudentAsync(admin);
        var charge = await AddChargeAsync(admin, studentId, 750.25m, "2020-01-01");
        AssertMatches(document, "/api/students/{id}/charges", "post", "201", charge);
        var payment = await CreatePaymentAsync(admin, studentId, 500.5m, concession: 10);
        AssertMatches(document, "/api/payments", "post", "201", payment);
        var paymentId = payment.GetProperty("id").GetString();

        var gets = new (HttpClient Client, string Url, string Path)[]
        {
            (admin, "/api/health", "/api/health"),
            (admin, "/api/auth/me", "/api/auth/me"),
            (superAdmin, "/api/auth/me", "/api/auth/me"),
            (admin, "/api/students", "/api/students"),
            (admin, "/api/students?page=1&pageSize=5", "/api/students"),
            (admin, $"/api/students/{studentId}", "/api/students/{id}"),
            (admin, $"/api/students/{studentId}/fee-status", "/api/students/{id}/fee-status"),
            (admin, $"/api/students/{studentId}/ledger", "/api/students/{id}/ledger"),
            (admin, $"/api/payments/{paymentId}", "/api/payments/{id}"),
            (admin, $"/api/payments/{paymentId}/receipt", "/api/payments/{id}/receipt"),
            (admin, "/api/students/classes", "/api/students/classes"),
            (superAdmin, "/api/schools", "/api/schools"),
            (admin, $"/api/schools/{ApiFactory.SeedSchoolId}", "/api/schools/{id}"),
            (admin, "/api/charge-rules", "/api/charge-rules"),
            (admin, "/api/charge-types", "/api/charge-types"),
            (admin, "/api/transport-fees", "/api/transport-fees"),
            (admin, "/api/fee-structures", "/api/fee-structures"),
            (superAdmin, "/api/users", "/api/users"),
            // SuperAdmin: includes global entries (no school), e.g. SuperAdmin logins.
            (superAdmin, "/api/audit-log?page=1&pageSize=200", "/api/audit-log"),
            (admin, "/api/dashboards/executive", "/api/dashboards/executive"),
            (admin, "/api/dashboards/defaulters", "/api/dashboards/defaulters"),
            (admin, "/api/dashboards/concessions", "/api/dashboards/concessions"),
            (admin, "/api/reports/daily-collection", "/api/reports/daily-collection"),
            (admin, "/api/reports/collection-summary", "/api/reports/collection-summary"),
            (admin, "/api/reports/class-dues", "/api/reports/class-dues"),
            (admin, "/api/reports/defaulters", "/api/reports/defaulters"),
            (admin, "/api/reports/defaulters?classId=cls-nur", "/api/reports/defaulters"),
            (admin, "/api/reports/concessions", "/api/reports/concessions"),
        };

        foreach (var (client, url, path) in gets)
        {
            var response = await client.GetAsync(url);
            await AssertStatusAsync(response, HttpStatusCode.OK);
            AssertMatches(document, path, "get", "200", await ReadJsonAsync(response), url);
        }
    }

    [Fact]
    public async Task The_schema_check_reports_undocumented_missing_and_unexpected_null_properties()
    {
        var document = await GetDocumentAsync();
        var classRoom = JsonNode.Parse("""{ "$ref": "#/components/schemas/ClassRoom" }""")!;
        using var json = JsonDocument.Parse("""{ "id": null, "schoolId": "s1", "sortOrder": "1", "extra": true }""");

        var errors = Validate(document, classRoom, json.RootElement, "$");

        Assert.Contains("$.extra: is sent but not documented", errors);
        Assert.Contains("$.name: is required but missing", errors);
        Assert.Contains("$.id: is null but the schema is not nullable", errors);
        Assert.Contains("$.sortOrder: expected a number, got String", errors);
    }

    private async Task<JsonNode> GetDocumentAsync()
    {
        // Same generator and options as the build-time document committed as frontend/openapi.json (Development only).
        var response = await _factory.Admin.GetAsync("/swagger/v1/swagger.json");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private static void AssertMatches(JsonNode document, string path, string method, string status, JsonElement body, string? label = null)
    {
        var schema = document["paths"]?[path]?[method]?["responses"]?[status]?["content"]?["application/json"]?["schema"];
        Assert.True(schema is not null, $"{method.ToUpperInvariant()} {path} documents no JSON {status} response");
        var errors = Validate(document, schema!, body, "$");
        Assert.True(errors.Count == 0, $"{label ?? path} does not match its OpenAPI schema:\n{string.Join("\n", errors)}");
    }

    private static List<string> Validate(JsonNode document, JsonNode schema, JsonElement value, string at)
    {
        schema = Resolve(document, schema);
        var errors = new List<string>();

        if (schema["oneOf"] is JsonArray alternatives)
        {
            var results = alternatives.Select(alternative => Validate(document, alternative!, value, at)).ToList();
            if (results.All(result => result.Count > 0))
            {
                errors.Add($"{at}: matches none of the oneOf schemas ({string.Join(" | ", results.Select(r => r[0]))})");
            }

            return errors;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            if (schema["nullable"]?.GetValue<bool>() != true)
            {
                errors.Add($"{at}: is null but the schema is not nullable");
            }

            return errors;
        }

        switch (schema["type"]?.GetValue<string>())
        {
            case "object" when schema["properties"] is JsonObject properties:
                if (value.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"{at}: expected an object, got {value.ValueKind}");
                    break;
                }

                var actual = value.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var extra in actual.Where(name => !properties.ContainsKey(name)))
                {
                    errors.Add($"{at}.{extra}: is sent but not documented");
                }

                foreach (var required in (schema["required"] as JsonArray ?? new JsonArray()).Select(r => r!.GetValue<string>()))
                {
                    if (!actual.Contains(required))
                    {
                        errors.Add($"{at}.{required}: is required but missing");
                    }
                }

                foreach (var (name, propertySchema) in properties)
                {
                    if (value.TryGetProperty(name, out var propertyValue))
                    {
                        errors.AddRange(Validate(document, propertySchema!, propertyValue, $"{at}.{name}"));
                    }
                }

                break;
            case "array":
                if (value.ValueKind != JsonValueKind.Array)
                {
                    errors.Add($"{at}: expected an array, got {value.ValueKind}");
                    break;
                }

                var index = 0;
                foreach (var item in value.EnumerateArray())
                {
                    errors.AddRange(Validate(document, schema["items"]!, item, $"{at}[{index++}]"));
                }

                break;
            case "string":
                if (value.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"{at}: expected a string, got {value.ValueKind}");
                    break;
                }

                if (schema["format"]?.GetValue<string>() == "date" && !IsoDate().IsMatch(value.GetString()!))
                {
                    errors.Add($"{at}: \"{value.GetString()}\" is not a yyyy-MM-dd date");
                }

                if (schema["enum"] is JsonArray allowed && !allowed.Any(option => option!.GetValue<string>() == value.GetString()))
                {
                    errors.Add($"{at}: \"{value.GetString()}\" is not one of the documented values");
                }

                break;
            case "integer" or "number":
                if (value.ValueKind != JsonValueKind.Number)
                {
                    errors.Add($"{at}: expected a number, got {value.ValueKind}");
                }

                break;
            case "boolean":
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    errors.Add($"{at}: expected a boolean, got {value.ValueKind}");
                }

                break;
        }

        return errors;
    }

    private static JsonNode Resolve(JsonNode document, JsonNode schema)
    {
        while (schema["$ref"]?.GetValue<string>() is { } reference)
        {
            schema = document["components"]!["schemas"]![reference["#/components/schemas/".Length..]]!;
        }

        return schema;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex IsoDate();
}
