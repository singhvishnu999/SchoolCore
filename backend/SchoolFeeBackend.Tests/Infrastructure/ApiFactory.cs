using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;

namespace SchoolFeeBackend.Tests.Infrastructure;

/// <summary>
/// Hosts the real API in-process against a throwaway Postgres database. Created once per test run (collection fixture):
/// startup applies all EF migrations to the empty database and runs the Development demo seed, then one client per
/// seeded role logs in once (the login rate limiter is per username and process-wide) and is reused by every test.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SuperAdminUser = "vishnu.admin";
    public const string SuperAdminPassword = "Super@2026!";
    public const string AdminUser = "admin.rps";
    public const string AdminPassword = "Admin@2026!";
    public const string StaffUser = "staff.meena";
    public const string StaffPassword = "Staff@2026!";
    public const string SeedSchoolId = "sch-rohtas";

    private const string ConnectionStringKey = "ConnectionStrings:DefaultConnection";
    private const string ConnectionStringEnvironmentKey = "ConnectionStrings__DefaultConnection";

    private readonly TestDatabase _database = new();
    private string? _previousEnvironmentConnectionString;

    public HttpClient SuperAdmin { get; private set; } = default!;
    public HttpClient Admin { get; private set; } = default!;
    public HttpClient Staff { get; private set; } = default!;

    public string DatabaseName => _database.Name;

    /// <summary>
    /// When set, the app's business clock (SchoolClock: fee status, payment dates, charge generation...) reads this UTC
    /// instant instead of the real time. Integration tests share one collection and run sequentially, so a test may
    /// set it; use <see cref="FreezeClock"/> so it is always reset.
    /// </summary>
    public DateTimeOffset? ClockUtcOverride { get; set; }

    /// <summary>Freezes the app's business clock at a UTC instant until the returned handle is disposed.</summary>
    public IDisposable FreezeClock(DateTimeOffset utcInstant)
    {
        ClockUtcOverride = utcInstant;
        return new ClockReset(this);
    }

    private sealed class ClockReset(ApiFactory factory) : IDisposable
    {
        public void Dispose() => factory.ClockUtcOverride = null;
    }

    public async Task InitializeAsync()
    {
        await _database.CreateAsync();
        try
        {
            await StartAsync();
        }
        catch
        {
            await _database.DropAsync();
            throw;
        }
    }

    private async Task StartAsync()
    {
        // Program.cs reads the connection string from builder.Configuration before Build(). Environment variables
        // are loaded by WebApplication.CreateBuilder after appsettings*.json, so this override always wins; UseSetting
        // below (command-line-level precedence) is applied too, as a second guard.
        _previousEnvironmentConnectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvironmentKey);
        Environment.SetEnvironmentVariable(ConnectionStringEnvironmentKey, _database.ConnectionString);

        // Starts the host: Database.Migrate() + SeedData.Initialize() run here.
        using var probe = CreateClient();
        var health = await probe.GetAsync("/api/health");
        health.EnsureSuccessStatusCode();

        // Fail fast (and loudly) if the app is not using the throwaway database.
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
            var actualDatabase = db.Database.GetDbConnection().Database;
            if (actualDatabase != _database.Name)
            {
                throw new InvalidOperationException($"The API under test is connected to '{actualDatabase}' instead of the throwaway database '{_database.Name}'.");
            }
        }

        SuperAdmin = await LoginClientAsync(SuperAdminUser, SuperAdminPassword);
        Admin = await LoginClientAsync(AdminUser, AdminPassword);
        Staff = await LoginClientAsync(StaffUser, StaffPassword);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting(ConnectionStringKey, _database.ConnectionString);
        builder.ConfigureServices(services => services.AddSingleton(new SchoolClock(() => ClockUtcOverride ?? DateTimeOffset.UtcNow)));
    }

    /// <summary>A client without the auth cookie.</summary>
    public HttpClient CreateAnonymousClient() => CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    public async Task<HttpClient> LoginClientAsync(string username, string password)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Login as {username} failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }

        return client;
    }

    /// <summary>
    /// A DI scope for trusted test code (direct database access, calling services in-process): there is no HTTP request
    /// and therefore no tenant, so the scope is pinned to all schools - otherwise SchoolFeeContext's fail-closed tenant
    /// filters would hide every row.
    /// </summary>
    public IServiceScope CreateTrustedScope() => CreateTrustedScope(Services);

    public static IServiceScope CreateTrustedScope(IServiceProvider services)
    {
        var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<HttpTenantContext>().UseFixed(FixedTenantContext.AllSchools);
        return scope;
    }

    public async Task WithDbAsync(Func<SchoolFeeContext, Task> action)
    {
        using var scope = CreateTrustedScope();
        await action(scope.ServiceProvider.GetRequiredService<SchoolFeeContext>());
    }

    public async Task<T> WithDbAsync<T>(Func<SchoolFeeContext, Task<T>> action)
    {
        using var scope = CreateTrustedScope();
        return await action(scope.ServiceProvider.GetRequiredService<SchoolFeeContext>());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        try
        {
            SuperAdmin?.Dispose();
            Admin?.Dispose();
            Staff?.Dispose();
            await base.DisposeAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConnectionStringEnvironmentKey, _previousEnvironmentConnectionString);
            await _database.DropAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Api";
}
