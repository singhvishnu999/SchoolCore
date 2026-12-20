using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// The single-container production setup (Dockerfile / Render): Production environment, the built React app in wwwroot,
/// ReverseProxy:Enabled, no demo seed and a bootstrap SuperAdmin from configuration. Uses its own throwaway database and
/// host, and passes all settings with UseSetting (never process-wide environment variables, which other tests use).
/// </summary>
public sealed class DeployHostingTests : IClassFixture<DeployHostingTests.ProductionHost>
{
    private readonly ProductionHost _host;

    public DeployHostingTests(ProductionHost host) => _host = host;

    /// <summary>One Production-mode host (and database) shared by the tests of this class.</summary>
    public sealed class ProductionHost : IAsyncLifetime
    {
        public const string OwnerPassword = "DeployOwner1";
        private const string IndexHtml = "<!doctype html><html><body><div id=\"root\"></div></body></html>";

        private readonly TestDatabase _database = new();
        public string OwnerUsername { get; } = $"deploy_owner_{Guid.NewGuid():N}"[..24];
        private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"schoolfee_webroot_{Guid.NewGuid():N}");
        public WebApplicationFactory<Program> Factory { get; private set; } = default!;

        public async Task InitializeAsync()
        {
            Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
            await File.WriteAllTextAsync(Path.Combine(_webRoot, "index.html"), IndexHtml);
            await File.WriteAllTextAsync(Path.Combine(_webRoot, "assets", "index-abc123.js"), "console.log('app');");

            await _database.CreateAsync();
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseWebRoot(_webRoot);
                builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
                builder.UseSetting("Jwt:Key", Convert.ToBase64String(Guid.NewGuid().ToByteArray()) + Convert.ToBase64String(Guid.NewGuid().ToByteArray()));
                builder.UseSetting("ReverseProxy:Enabled", "true");
                builder.UseSetting("Bootstrap:SuperAdminUsername", OwnerUsername);
                builder.UseSetting("Bootstrap:SuperAdminPassword", OwnerPassword);
            });
        }

        public async Task DisposeAsync()
        {
            try
            {
                await Factory.DisposeAsync();
            }
            finally
            {
                await _database.DropAsync();
                try { Directory.Delete(_webRoot, recursive: true); } catch (IOException) { }
            }
        }
    }

    /// <summary>A browser request as Render forwards it: plain HTTP to the container, X-Forwarded-Proto: https.</summary>
    private HttpClient CreateClient()
    {
        var client = _host.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://schoolcore.example/"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        return client;
    }

    [Fact]
    public async Task Spa_index_and_deep_links_are_served_and_always_revalidated()
    {
        using var client = CreateClient();
        foreach (var path in new[] { "/", "/students/some-id", "/receipt/123" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("id=\"root\"", await response.Content.ReadAsStringAsync());
            Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        }
    }

    [Fact]
    public async Task Hashed_assets_are_cached_and_missing_files_are_404_not_the_spa()
    {
        using var client = CreateClient();
        var asset = await client.GetAsync("/assets/index-abc123.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Contains("immutable", asset.Headers.CacheControl?.ToString());

        var missing = await client.GetAsync("/assets/index-old999.js");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.DoesNotContain("id=\"root\"", await missing.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_api_routes_are_404_and_never_the_spa()
    {
        using var client = CreateClient();
        foreach (var path in new[] { "/api/does-not-exist", "/api/students/x/unknown" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("id=\"root\"", await response.Content.ReadAsStringAsync());
        }

        // Real API routes still require authentication.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/students")).StatusCode);
    }

    [Fact]
    public async Task Https_requests_behind_the_proxy_get_hsts_and_no_redirect()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"Production\"", await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Bootstrap_superadmin_signs_in_with_a_secure_cookie_and_no_demo_accounts_exist()
    {
        using var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = _host.OwnerUsername, password = ProductionHost.OwnerPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.DoesNotContain("token", await login.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("auth_token=", StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);

        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.Add("Cookie", cookie.Split(';')[0]);
        var meResponse = await client.SendAsync(me);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        Assert.Contains("\"SuperAdmin\"", await meResponse.Content.ReadAsStringAsync());

        var demo = await client.PostAsJsonAsync("/api/auth/login", new { username = ApiFactory.SuperAdminUser, password = ApiFactory.SuperAdminPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, demo.StatusCode);
    }
}
