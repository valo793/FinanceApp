using System.Text;
using Asp.Versioning;
using FinanceApp.Api.Middleware;
using FinanceApp.Application.Validation;
using FinanceApp.Infrastructure;
using FinanceApp.Infrastructure.Configuration;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;

// --migrate-schema-only applies the pending EF Core migrations and exits: no HTTP, no hosted services, no JWT key
// and no analytics backfill. Exit code 0 on success, 1 on failure. The connection comes from configuration
// (appsettings, environment, command line) or from ConnectionStrings:DefaultConnectionFile.
const string MigrateSchemaOnly = "--migrate-schema-only";
var migrateSchemaOnly = args.Contains(MigrateSchemaOnly, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(x => x != MigrateSchemaOnly).ToArray());

try
{
    builder.Configuration.LoadFileSecret("ConnectionStrings:DefaultConnection");
}
catch (Exception ex) when (migrateSchemaOnly)
{
    Console.Error.WriteLine($"Schema migration failed: {ex.Message}");
    Environment.ExitCode = 1;
    return;
}
builder.Configuration.LoadFileSecret("Jwt:SigningKey");

builder.Host.UseSerilog((context, configuration) =>
{
    configuration.ReadFrom.Configuration(context.Configuration)
        .WriteTo.Console();
});

builder.Services.AddInfrastructure(builder.Configuration);

if (migrateSchemaOnly)
{
    await using var migrationApp = builder.Build();
    var log = migrationApp.Logger;
    try
    {
        await using var scope = migrationApp.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Database;
        var pending = (await database.GetPendingMigrationsAsync()).ToList();
        log.LogInformation("Schema migration: {Count} pending {Migrations}", pending.Count, pending);
        await database.MigrateAsync();
        log.LogInformation("Schema migration: applied {Applied}", (await database.GetAppliedMigrationsAsync()).ToList());
    }
    catch (Exception ex)
    {
        log.LogCritical(ex, "Schema migration failed.");
        Environment.ExitCode = 1;
    }
    return;
}

builder.Services.AddControllers(options => options.Filters.Add<RequestValidationFilter>());
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
});

builder.Services.AddRequestValidators();
builder.Services.AddFinanceRateLimits(builder.Configuration);

var key = RequireSetting(builder.Configuration, "Jwt:SigningKey");
var issuer = RequireSetting(builder.Configuration, "Jwt:Issuer");
var audience = RequireSetting(builder.Configuration, "Jwt:Audience");
if (Encoding.UTF8.GetByteCount(key) < 32)
{
    throw new InvalidOperationException("JWT signing key must contain at least 32 UTF-8 bytes.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.MapInboundClaims = false;
        options.TokenValidationParameters = JwtTokenService.AccessTokenValidation(issuer, audience, key);
        options.Events = new JwtBearerEvents
        {
            // Challenge tokens already fail on their audience; this also refuses any older one
            // issued before the audiences were split.
            OnTokenValidated = context =>
            {
                if (context.Principal?.HasClaim(JwtTokenService.MfaPendingClaim, "true") == true)
                {
                    context.Fail("MFA challenge tokens cannot be used as access tokens.");
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

// builder.Services.AddOpenTelemetry()
//     .ConfigureResource(resource => resource.AddService("FinanceApp.Api"))
//     .WithTracing(tracing =>
//     {
//         tracing
//             .AddAspNetCoreInstrumentation()
//             .AddHttpClientInstrumentation()
//             .AddConsoleExporter();
//     })
//     .WithMetrics(metrics =>
//     {
//         metrics
//             .AddAspNetCoreInstrumentation()
//             .AddRuntimeInstrumentation()
//             .AddConsoleExporter();
//     });

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Validation failed",
            Type = "https://httpstatuses.com/400"
        };

        return new BadRequestObjectResult(problem);
    };
});

builder.Services.AddHealthChecks().AddCheck<FinanceApp.Infrastructure.Persistence.DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

var migrate = args.Contains("--migrate", StringComparer.Ordinal);
if (migrate || args.Contains("--backfill-analytics", StringComparer.Ordinal))
{
    using var scope = app.Services.CreateScope();
    if (migrate)
    {
        scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Database.Migrate();
    }

    // Runs with the migration because the API that follows rebuilds positions from these events.
    var dryRun = args.Contains("--dry-run", StringComparer.Ordinal);
    var changes = await scope.ServiceProvider.GetRequiredService<AnalyticsBackfill>().RunAsync(dryRun, CancellationToken.None);
    foreach (var change in changes)
    {
        app.Logger.LogInformation("Analytics backfill {Change}", change);
    }
    app.Logger.LogInformation("Analytics backfill: {Count} rows {Outcome}", changes.Count, dryRun ? "would be added" : "added");
    return;
}

app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
app.UseAuthentication();
app.UseAuthorization();
// After authentication, so the external-data limit can count per person.
app.UseRateLimiter();
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

static string RequireSetting(IConfiguration configuration, string key)
{
    var value = configuration[key];
    if (string.IsNullOrWhiteSpace(value))
    {
        throw new InvalidOperationException($"Required configuration '{key}' is missing.");
    }

    return value;
}
