using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using SchoolFeeBackend.Dtos;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SchoolFeeBackend.Infrastructure;

/// <summary>
/// Swagger/OpenAPI generation. The document is the frontend's API contract: <c>npm run generate:api</c> (frontend) builds
/// this project, writes the document to frontend/openapi.json and generates TypeScript types from it, and CI fails when
/// the committed files are out of date. Endpoint metadata (WithName = operationId, Produces*, Accepts) lives next to each
/// MapXxx call in Endpoints/*.cs.
/// </summary>
public static class OpenApiSetup
{
    public const string DocumentName = "v1";

    /// <summary>
    /// True when the app was started by the build-time OpenAPI generator (Microsoft.Extensions.ApiDescription.Server's
    /// GetDocument.Insider) only to read endpoint metadata: there is no database then.
    /// </summary>
    public static bool IsGeneratingDocument { get; } =
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    public static void Configure(SwaggerGenOptions options)
    {
        options.SwaggerDoc(DocumentName, new OpenApiInfo { Title = "SchoolCore API", Version = DocumentName });
        // `string` is non-null and `string?` is nullable in the document, exactly as in the C# DTOs.
        options.SupportNonNullableReferenceTypes();
        options.SchemaFilter<ContractSchemaFilter>();
        options.OperationFilter<ContractOperationFilter>();
    }

    /// <summary>
    /// String values the API guarantees for a property (validated on input or only ever set by the server). Properties not
    /// listed are free text as far as the API is concerned, even when the UI offers a fixed list (school/student status,
    /// gender, payment mode, charge type names).
    /// </summary>
    private static readonly Dictionary<(Type Type, string Property), string[]> StringEnums = new()
    {
        [(typeof(AuthUserDto), "role")] = Roles,
        [(typeof(UserDto), "role")] = Roles,
        [(typeof(UserCreateRequest), "role")] = Roles,
        [(typeof(UserUpdateRequest), "role")] = Roles,
        [(typeof(PaymentDto), "status")] = RecordStatuses,
        [(typeof(StudentChargeDto), "status")] = RecordStatuses,
    };

    private static string[] Roles => new[] { "SuperAdmin", "Admin", "Staff" };

    /// <summary>Payments and charges are created "Active" and only ever change to "Voided".</summary>
    private static string[] RecordStatuses => new[] { "Active", "Voided" };

    private sealed class ContractSchemaFilter : ISchemaFilter
    {
        public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
        {
            if (schema is not OpenApiSchema concrete || concrete.Properties is null || concrete.Properties.Count == 0)
            {
                return;
            }

            // Responses always carry every property (System.Text.Json writes nulls too), so every property of a response
            // DTO is required; nullable ones are `T | null`. A request body (*Request) must send every non-nullable
            // property (an omitted int/decimal/bool would silently bind as 0/false) plus the [Required] ones; nullable
            // properties are optional (omitted = null).
            var type = context.Type;
            if (type.Namespace?.StartsWith("SchoolFeeBackend", StringComparison.Ordinal) == true)
            {
                var required = type.Name.EndsWith("Request", StringComparison.Ordinal)
                    ? concrete.Properties
                        .Where(property => concrete.Required?.Contains(property.Key) == true || !IsNullable(property.Value))
                        .Select(property => property.Key)
                    : concrete.Properties.Keys;
                concrete.Required = new SortedSet<string>(required, StringComparer.Ordinal);
            }

            foreach (var (name, property) in concrete.Properties)
            {
                if (property is OpenApiSchema propertySchema && StringEnums.TryGetValue((type, name), out var values))
                {
                    propertySchema.Enum = values.Select(value => (JsonNode)JsonValue.Create(value)!).ToList();
                }
            }
        }
    }

    private static bool IsNullable(IOpenApiSchema schema)
        => schema.Type is { } schemaType && schemaType.HasFlag(JsonSchemaType.Null);

    private sealed class ContractOperationFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;

            foreach (var parameter in metadata.OfType<OpenApiQueryParameterMetadata>())
            {
                operation.Parameters ??= new List<IOpenApiParameter>();
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = parameter.Name,
                    In = ParameterLocation.Query,
                    Description = parameter.Description,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                });
            }

            foreach (var form in metadata.OfType<OpenApiFormBodyMetadata>())
            {
                operation.RequestBody = new OpenApiRequestBody
                {
                    Required = true,
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["multipart/form-data"] = new OpenApiMediaType
                        {
                            Schema = context.SchemaGenerator.GenerateSchema(form.Type, context.SchemaRepository),
                        },
                    },
                };
            }

            foreach (var alternative in metadata.OfType<OpenApiAlternativeResponseMetadata>())
            {
                var key = alternative.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (operation.Responses?.TryGetValue(key, out var response) != true
                    || response!.Content?.TryGetValue("application/json", out var media) != true
                    || media!.Schema is null)
                {
                    throw new InvalidOperationException($"{operation.OperationId}: declare .Produces(...) for {key} before an alternative response.");
                }

                var alternativeSchema = context.SchemaGenerator.GenerateSchema(alternative.Type, context.SchemaRepository);
                ((OpenApiMediaType)media).Schema = new OpenApiSchema { OneOf = new List<IOpenApiSchema> { media.Schema, alternativeSchema } };
            }
        }
    }
}

/// <summary>Documents a query parameter the handler reads from the request itself (not bound by a handler argument).</summary>
public sealed record OpenApiQueryParameterMetadata(string Name, string Description);

/// <summary>Documents a multipart/form-data request body the handler reads from the request itself.</summary>
public sealed record OpenApiFormBodyMetadata(Type Type);

/// <summary>Documents a second JSON shape for a status code already declared with Produces (rendered as oneOf).</summary>
public sealed record OpenApiAlternativeResponseMetadata(int StatusCode, Type Type);
