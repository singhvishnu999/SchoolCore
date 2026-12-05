using System.Text.Json;
using Npgsql;

namespace SchoolFeeBackend.Tests.Infrastructure;

/// <summary>
/// Creates and drops a uniquely named, throwaway Postgres database for one test run.
/// Server connection: env var TEST_DB_CONNECTION (e.g. "Host=localhost;Port=5432;Username=postgres;Password=postgres"),
/// falling back to the dev connection string in SchoolFeeBackend/appsettings.Development.json. Only the server/credentials
/// are taken from it: the database name is always replaced, so the real dev database is never used.
/// </summary>
public sealed class TestDatabase
{
    public const string NamePrefix = "schoolfee_test_";

    private readonly string _adminConnectionString;

    public TestDatabase()
    {
        Name = NamePrefix + Guid.NewGuid().ToString("N");

        var server = new NpgsqlConnectionStringBuilder(ResolveServerConnectionString());

        var admin = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = "postgres", Pooling = false };
        _adminConnectionString = admin.ConnectionString;

        var app = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = Name };
        ConnectionString = app.ConnectionString;
    }

    public string Name { get; }

    /// <summary>Connection string the application under test uses (points at the throwaway database).</summary>
    public string ConnectionString { get; }

    public async Task CreateAsync()
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{Name}\"", connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DropAsync()
    {
        // Release pooled connections the app still holds to this database before dropping it.
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }

    private static string ResolveServerConnectionString()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return fromEnvironment;
        }

        var settingsPath = FindDevelopmentSettings()
            ?? throw new InvalidOperationException(
                "TEST_DB_CONNECTION is not set and SchoolFeeBackend/appsettings.Development.json could not be found.");

        using var document = JsonDocument.Parse(File.ReadAllText(settingsPath), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var connectionString = document.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString();
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("TEST_DB_CONNECTION is not set and the dev connection string is empty.");
        }

        return connectionString;
    }

    private static string? FindDevelopmentSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "SchoolFeeBackend", "appsettings.Development.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
