using System.Text;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Endpoints;
using SchoolFeeBackend.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Query", LogLevel.None);

builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
// The OpenAPI document is the frontend's API contract (frontend/openapi.json -> src/api/schema.d.ts): see OpenApiSetup.
builder.Services.AddSwaggerGen(OpenApiSetup.Configure);

// Browser origins allowed to call the API with the auth cookie. Development defaults to the Vite dev server
// (appsettings.Development.json); production must configure Cors:AllowedOrigins (e.g. Cors__AllowedOrigins__0).
var corsOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Select(origin => origin.Trim().TrimEnd('/'))
    .ToArray();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .WithOrigins(corsOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

// Behind a reverse proxy (nginx, IIS ARR, a load balancer) the TCP peer is the proxy, so the client IP used for login
// throttling must come from X-Forwarded-For. That header is client-controlled, so it is only honoured when explicitly
// enabled (ReverseProxy:Enabled=true), and then only from the configured proxies.
var reverseProxyEnabled = builder.Configuration.GetValue<bool>("ReverseProxy:Enabled");
var trustAnyProxy = false;
if (reverseProxyEnabled)
{
    var knownProxies = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? Array.Empty<string>();
    var knownNetworks = builder.Configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? Array.Empty<string>();
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        // Number of proxy hops in front of the app (1 for a single proxy). Configurable for hosts with an extra edge layer.
        options.ForwardLimit = Math.Max(1, builder.Configuration.GetValue<int?>("ReverseProxy:ForwardLimit") ?? 1);
        options.KnownProxies.Clear();
        options.KnownNetworks.Clear();
        foreach (var proxy in knownProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            options.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));
        }

        foreach (var network in knownNetworks.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var parts = network.Trim().Split('/');
            options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse(parts[0]), parts.Length > 1 ? int.Parse(parts[1]) : 32));
        }

        // No proxies configured: trust the forwarded headers from ANY peer. This is only safe when the app is reachable
        // exclusively through the proxy (e.g. bound to localhost or a private network); a warning is logged at startup.
    });
    trustAnyProxy = knownProxies.All(string.IsNullOrWhiteSpace) && knownNetworks.All(string.IsNullOrWhiteSpace);
}

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("A database connection string is required.");
}
// Accept provider URLs (postgresql://user:pass@host/db?sslmode=require) as well as Npgsql key=value strings.
connectionString = DatabaseUrl.ToNpgsqlConnectionString(connectionString);

// The request's tenant (from the authenticated user) drives SchoolFeeContext's global school filters and audit trail.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<HttpTenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<HttpTenantContext>());
builder.Services.AddDbContext<SchoolFeeContext>(options =>
    options.UseNpgsql(connectionString)
        .EnableSensitiveDataLogging(false)
        .EnableDetailedErrors(false));

var jwtSection = builder.Configuration.GetSection("Jwt");
var jwtKey = jwtSection["Key"];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    throw new InvalidOperationException("A JWT signing key is required.");
}

// HS256 requires a key of at least 256 bits.
if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException("The JWT signing key must be at least 32 bytes long.");
}

// The development key is committed to source control; never accept it outside Development.
if (!builder.Environment.IsDevelopment() && jwtKey == "SchoolFeeBackendSuperSecretKey123!")
{
    throw new InvalidOperationException("The development JWT signing key must not be used outside Development. Configure Jwt:Key (e.g. via the Jwt__Key environment variable).");
}

var jwtSettings = new JwtSettings
{
    Key = jwtKey,
    Issuer = jwtSection["Issuer"] ?? "rohtas-erp",
    Audience = jwtSection["Audience"] ?? "rohtas-erp-users",
    ExpireMinutes = int.TryParse(jwtSection["ExpireMinutes"], out var minutes) ? minutes : 1440,
};

builder.Services.AddSingleton(jwtSettings);
builder.Services.AddSingleton<RateLimitService>();
builder.Services.AddScoped<PasswordService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Cookies.TryGetValue("auth_token", out var cookieToken) && !string.IsNullOrWhiteSpace(cookieToken))
            {
                context.Token = cookieToken;
            }

            return Task.CompletedTask;
        },
        // Reject tokens for accounts that were deleted or deactivated, whose role/school changed, whose security stamp was
        // rotated (password change/reset, deactivation) after the token was issued, and tokens revoked by logout.
        // One round trip per request: the user row plus an EXISTS probe on RevokedTokens' primary key.
        OnTokenValidated = async context =>
        {
            var principal = context.Principal;
            var userId = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var jti = principal?.FindFirstValue(JwtRegisteredClaimNames.Jti);
            var stamp = principal?.FindFirstValue(AuthService.SecurityStampClaim);
            if (principal is null || string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(jti) || string.IsNullOrWhiteSpace(stamp))
            {
                // Includes tokens issued before security stamps/jti existed: those users simply sign in again.
                context.Fail("The token does not identify a user session.");
                return;
            }

            var db = context.HttpContext.RequestServices.GetRequiredService<SchoolFeeContext>();
            var account = await db.AppUsers
                // Runs while the token is being validated, before the request has a user, so the tenant filter would
                // hide every account; this looks up exactly the token's own account by id.
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Active, u.Role, u.SchoolId, u.SecurityStamp, Revoked = db.RevokedTokens.Any(r => r.Jti == jti) })
                .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

            var tokenSchoolId = principal.FindFirstValue("schoolId");
            var accountSchoolId = string.IsNullOrWhiteSpace(account?.SchoolId) ? null : account!.SchoolId;
            if (account is null
                || !account.Active
                || account.Revoked
                || account.SecurityStamp != stamp
                || account.Role != principal.FindFirstValue(ClaimTypes.Role)
                || accountSchoolId != (string.IsNullOrWhiteSpace(tokenSchoolId) ? null : tokenSchoolId))
            {
                context.Fail("The account for this token is no longer valid.");
            }
        }
    };
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwtSettings.Issuer,
        ValidateAudience = true,
        ValidAudience = jwtSettings.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Key)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
    };
});

builder.Services.AddAuthorization(options =>
{
    // Tenant isolation lives in TenantScope (fail-closed: a non-SuperAdmin without a school sees nothing). As defence in
    // depth, every non-SuperAdmin caller must also carry a school claim to reach any endpoint at all.
    options.DefaultPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            context.User.IsInRole("SuperAdmin")
            || !string.IsNullOrWhiteSpace(context.User.FindFirst("schoolId")?.Value))
        .Build();

    options.AddPolicy("RequireAdminOrSuperAdmin", policy =>
        policy.RequireAuthenticatedUser().RequireRole("Admin", "SuperAdmin"));

    options.AddPolicy("RequireSuperAdmin", policy =>
        policy.RequireAuthenticatedUser().RequireRole("SuperAdmin"));
});

// Register antiforgery services for endpoints that accept form data (file uploads)
builder.Services.AddAntiforgery();

builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<StudentService>();
builder.Services.AddScoped<StudentChargeService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<ChargeRuleService>();
builder.Services.AddScoped<ReferenceService>();
builder.Services.AddScoped<TransportFeeService>();
builder.Services.AddScoped<FeeStructureService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<AuditLogService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<StudentImportService>();
builder.Services.AddScoped<AcademicYearRolloverService>();
builder.Services.AddScoped<ReminderService>();

var app = builder.Build();

// Single-container deployment: the built React app is copied into wwwroot and served from the same origin as the API,
// so the auth cookie stays first-party and no CORS setup is needed. In local development wwwroot is absent and Vite
// serves the frontend instead.
var spaIndexPath = app.Environment.WebRootPath is { } webRoot ? Path.Combine(webRoot, "index.html") : null;
var serveSpa = spaIndexPath is not null && File.Exists(spaIndexPath);

if (reverseProxyEnabled)
{
    if (trustAnyProxy)
    {
        app.Logger.LogWarning("ReverseProxy:Enabled is true but no ReverseProxy:KnownProxies/KnownNetworks are configured: X-Forwarded-For is trusted from any peer. Make sure the API is only reachable through the proxy.");
    }

    // Must run first so every later component (HTTPS redirection, login throttling) sees the real client address.
    app.UseForwardedHeaders();
}

if (corsOrigins.Length == 0 && !serveSpa && !app.Environment.IsDevelopment())
{
    app.Logger.LogWarning("Cors:AllowedOrigins is empty: browsers on other origins (e.g. the web frontend) cannot call this API. Configure Cors__AllowedOrigins__0.");
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exceptionHandlerPathFeature = context.Features.Get<IExceptionHandlerPathFeature>();
        var exception = exceptionHandlerPathFeature?.Error;
        if (exception is ValidationException validationException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new
            {
                errors = new { general = new[] { ExceptionMessageMapper.ToUserMessage(validationException) } }
            });
            return;
        }

        // Money columns are numeric(12,2): an amount of 10,000,000,000 or more is a client error, not a server fault.
        if (exception is DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.NumericValueOutOfRange } })
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new
            {
                errors = new { general = new[] { "An amount is too large. Amounts must be below 10,000,000,000." } }
            });
            return;
        }

        // Malformed/missing request bodies (thrown by minimal APIs in Development, and by e.g. oversized form reads) are
        // client errors: keep their 4xx status instead of reporting a 500.
        if (exception is BadHttpRequestException badRequestException)
        {
            context.Response.StatusCode = badRequestException.StatusCode;
            await context.Response.WriteAsJsonAsync(new
            {
                errors = new { general = new[] { "The request is missing required data or is malformed." } }
            });
            return;
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            error = ExceptionMessageMapper.ToUserMessage(exception ?? new InvalidOperationException("The operation could not be completed."))
        });
    });
});
app.UseStatusCodePages();
app.UseCors();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

var spaStaticFileOptions = new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        // Vite emits content-hashed file names under /assets, so those can be cached forever; everything else
        // (index.html in particular) must be revalidated so a new deploy is picked up immediately.
        context.Context.Response.Headers.CacheControl =
            context.Context.Request.Path.StartsWithSegments("/assets")
                ? "public, max-age=31536000, immutable"
                : "no-cache";
    },
};
if (serveSpa)
{
    app.UseDefaultFiles();
    app.UseStaticFiles(spaStaticFileOptions);
}

app.UseAuthentication();
app.UseAuthorization();
// Enable antiforgery middleware required by endpoints that bind form data (IFormFile).
app.UseAntiforgery();

// Build-time OpenAPI generation (frontend: npm run generate:api) starts this app only to read endpoint metadata and has no
// database: skip migrations and seeding then.
if (!OpenApiSetup.IsGeneratingDocument)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
    db.Database.Migrate();
    if (app.Environment.IsDevelopment())
    {
        // Demo school, fake students/payments and well-known test accounts: local development only.
        SeedData.Initialize(db);
    }
    else
    {
        // Production: never seed demo data or hard-coded credentials; optionally bootstrap one SuperAdmin from configuration.
        SeedData.EnsureBootstrapSuperAdmin(
            db,
            app.Configuration,
            scope.ServiceProvider.GetRequiredService<PasswordService>(),
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Bootstrap"));
    }

    // Every environment: the charge types the app generates charges with (tuition, transport, admission) must exist.
    SeedData.EnsureBuiltInChargeTypes(db, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Bootstrap"));
}

app.MapGet("/api/health", () => Results.Ok(new SchoolFeeBackend.Dtos.HealthResponse("ok", app.Environment.EnvironmentName)))
    .WithName("GetHealth")
    .WithTags("Health")
    .Produces<SchoolFeeBackend.Dtos.HealthResponse>();
app.MapAuthEndpoints();
app.MapStudentEndpoints();
app.MapStudentChargeEndpoints();
app.MapPaymentEndpoints();
app.MapChargeRuleEndpoints();
app.MapReferenceEndpoints();
app.MapTransportFeeEndpoints();
app.MapFeeStructureEndpoints();
app.MapDashboardEndpoints();
app.MapReportEndpoints();
app.MapAuditLogEndpoints();
app.MapUserEndpoints();
app.MapAcademicYearEndpoints();
app.MapReminderEndpoints();

if (serveSpa)
{
    // Unknown /api routes must stay JSON 404s instead of falling through to the React app.
    app.Map("/api/{**rest}", () => Results.NotFound());
    // Client-side routes (/students, /receipt/123, ...) are handled by React Router.
    app.MapFallbackToFile("index.html", spaStaticFileOptions);
}

app.Run();

// Exposes the implicit Program class to WebApplicationFactory<Program> in SchoolFeeBackend.Tests.
public partial class Program { }
