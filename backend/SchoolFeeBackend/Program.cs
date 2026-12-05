using System.Text;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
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
builder.Services.AddSwaggerGen();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .WithOrigins("http://localhost:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("A database connection string is required.");
}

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
        // Reject tokens for accounts that were deleted, deactivated, or whose role/school changed after the token was issued.
        OnTokenValidated = async context =>
        {
            var principal = context.Principal;
            var userId = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (principal is null || string.IsNullOrWhiteSpace(userId))
            {
                context.Fail("The token does not identify a user.");
                return;
            }

            var db = context.HttpContext.RequestServices.GetRequiredService<SchoolFeeContext>();
            var account = await db.AppUsers
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Active, u.Role, u.SchoolId })
                .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

            var tokenSchoolId = principal.FindFirstValue("schoolId");
            var accountSchoolId = string.IsNullOrWhiteSpace(account?.SchoolId) ? null : account!.SchoolId;
            if (account is null
                || !account.Active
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
    // Services treat a missing school id as "all schools", so every non-SuperAdmin caller must carry a school claim.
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
builder.Services.AddScoped<AuditLogService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<StudentImportService>();

var app = builder.Build();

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

app.UseAuthentication();
app.UseAuthorization();
// Enable antiforgery middleware required by endpoints that bind form data (IFormFile).
app.UseAntiforgery();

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
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", environment = app.Environment.EnvironmentName }));
app.MapAuthEndpoints();
app.MapStudentEndpoints();
app.MapStudentChargeEndpoints();
app.MapPaymentEndpoints();
app.MapChargeRuleEndpoints();
app.MapReferenceEndpoints();
app.MapTransportFeeEndpoints();
app.MapFeeStructureEndpoints();
app.MapDashboardEndpoints();
app.MapAuditLogEndpoints();
app.MapUserEndpoints();

app.Run();

// Exposes the implicit Program class to WebApplicationFactory<Program> in SchoolFeeBackend.Tests.
public partial class Program { }
