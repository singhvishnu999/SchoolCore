using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Several migrations are hand-written SQL, so the snapshot can agree with the model while the database they build does
/// not. These compare a fresh database (built only by the migrations) with the EF model itself.
/// </summary>
[Collection(ApiCollection.Name)]
public class SchemaModelMatchTests
{
    private readonly ApiFactory _factory;

    public SchemaModelMatchTests(ApiFactory factory) => _factory = factory;

    private Task<List<string[]>> QueryAsync(string sql) => _factory.WithDbAsync(async db =>
    {
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using DbDataReader reader = await command.ExecuteReaderAsync();
            var rows = new List<string[]>();
            while (await reader.ReadAsync())
            {
                rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i))!).ToArray());
            }

            return rows;
        }
        finally
        {
            await connection.CloseAsync();
        }
    });

    [Fact]
    public async Task Every_mapped_column_exists_with_the_models_type_and_nullability()
    {
        // numeric(p,s) is reported as data_type numeric plus its precision and scale; compare the full type.
        var columns = (await QueryAsync("SELECT table_name, column_name, data_type, is_nullable, numeric_precision, numeric_scale FROM information_schema.columns WHERE table_schema = 'public'"))
            .ToDictionary(r => $"{r[0]}.{r[1]}", r => (Type: r[2] == "numeric" && r[4] != "" ? $"numeric({r[4]},{r[5]})" : r[2], Nullable: r[3] == "YES"));

        var expected = await _factory.WithDbAsync(db => Task.FromResult(db.Model.GetEntityTypes()
            .SelectMany(e => e.GetProperties().Select(p =>
            {
                var table = e.GetTableName()!;
                var column = p.GetColumnName(StoreObjectIdentifier.Table(table, null))!;
                return (Key: $"{table}.{column}", StoreType: p.GetColumnType(), p.IsNullable);
            }))
            .ToList()));

        var problems = new List<string>();
        foreach (var (key, storeType, nullable) in expected)
        {
            if (!columns.TryGetValue(key, out var actual))
            {
                problems.Add($"{key}: missing");
                continue;
            }

            var normalizedExpected = storeType switch
            {
                "timestamp with time zone" => "timestamp with time zone",
                "timestamp without time zone" => "timestamp without time zone",
                _ => storeType,
            };
            if (!string.Equals(actual.Type, normalizedExpected, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{key}: type {actual.Type}, model {storeType}");
            }

            if (actual.Nullable != nullable)
            {
                problems.Add($"{key}: nullable {actual.Nullable}, model {nullable}");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public async Task Every_model_index_and_unique_constraint_exists()
    {
        var indexes = (await QueryAsync("SELECT tablename, indexname, indexdef FROM pg_indexes WHERE schemaname = 'public'"))
            .ToDictionary(r => r[1], r => (Table: r[0], Definition: r[2]));

        var expected = await _factory.WithDbAsync(db => Task.FromResult(db.Model.GetEntityTypes()
            .SelectMany(e => e.GetIndexes().Select(i => (Table: e.GetTableName()!, Name: i.GetDatabaseName()!, i.IsUnique)))
            .ToList()));

        Assert.Contains(expected, i => i.Name == "IX_Students_SchoolId_AdmissionNo" && i.IsUnique);
        var problems = new List<string>();
        foreach (var (table, name, unique) in expected)
        {
            if (!indexes.TryGetValue(name, out var actual) || actual.Table != table)
            {
                problems.Add($"{table}.{name}: missing");
            }
            else if (unique != actual.Definition.StartsWith("CREATE UNIQUE", StringComparison.Ordinal))
            {
                problems.Add($"{table}.{name}: unique {!unique} in the database, {unique} in the model");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
