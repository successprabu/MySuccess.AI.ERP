using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using MySuccess.Api;
using MySuccess.Domain;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var pilot = args.Contains("--local-pilot=true") ? LocalPilot.Configure(builder) : null;
var azureTest = pilot == null && Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") == "mysuccesserpapi";
if (azureTest)
{
    config["Clients:erp-test:Primary"] = config["CompanyId"];
    config[$"Clients:erp-test:Companies:{config.GetValue<Guid>("CompanyId"):N}"] = "Bhrama Enterprises";
    config["Clients:erp-test:Companies:33333333333333333333333333333333"] = "Second test company";
    config["Tally:CloudTest"] = "true";
    config["Tally:Company"] = "Bhrama Enterprises";
    config["Tally:From"] = "2025-04-01";
    config["Tally:To"] = "2026-03-31";
    config["Tally:Finance"] = "true";
    config["Tally:LocalPreview"] = "false";
}
var connection = config.GetConnectionString("Erp");
var hasDatabase = !string.IsNullOrWhiteSpace(connection);
var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(origins).WithMethods("GET", "POST", "PUT").WithHeaders("Content-Type", "Authorization", "X-Erp-Company")));
builder.Services.AddValidation();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
    {
        ["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" }
    };
    document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] }];
    return Task.CompletedTask;
}));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("readiness", _ => RateLimitPartition.GetFixedWindowLimiter(
        "database", _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("mail", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

if (hasDatabase)
{
    builder.Services.AddHttpClient("OrderPdf").ConfigurePrimaryHttpMessageHandler(() =>
        new HttpClientHandler { AllowAutoRedirect=false });
    builder.Services.AddScoped<AccountingProfile>();
    builder.Services.AddDbContext<ErpDb>(o => o.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));
    builder.Services.AddAuthentication(IdentityConstants.BearerScheme)
        .AddBearerToken(IdentityConstants.BearerScheme, o => o.BearerTokenExpiration = TimeSpan.FromHours(8));
    builder.Services.AddAuthorization();
    builder.Services.AddIdentityCore<AppUser>(o =>
        {
            o.User.RequireUniqueEmail = true;
            o.Password.RequiredLength = 10;
            o.Lockout.MaxFailedAccessAttempts = 5;
        })
        .AddRoles<IdentityRole<Guid>>()
        .AddEntityFrameworkStores<ErpDb>()
        .AddSignInManager()
        .AddClaimsPrincipalFactory<CompanyClaims>();
}

var app = builder.Build();
// Common normalized connector contract. Existing Tally URLs remain compatible.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/accounting/v1", out var tail))
        context.Request.Path = "/api/tally" + tail;
    await next();
});
app.UseRouting();
app.UseCors();
app.UseRateLimiter();
if (hasDatabase)
{
    app.UseAuthentication();
    app.UseCompanyAccess(config);
    app.UseAuthorization();
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api/tally") || context.Request.Path.StartsWithSegments("/api/quotations") ||
            context.Request.Path.StartsWithSegments("/api/purchase-orders") ||
            context.Request.Path.StartsWithSegments("/api/briefs") ||
            context.Request.Path.StartsWithSegments("/api/general") ||
            context.Request.Path.StartsWithSegments("/api/dashboard"))
        {
            context.Response.Headers.CacheControl = "private, no-store";
            var services = context.RequestServices;
            await services.GetRequiredService<AccountingProfile>().Resolve(context, services.GetRequiredService<ErpDb>());
        }
        await next();
    });
}

if (config.GetValue("ApiDocs:Enabled", true))
{
    app.MapOpenApi();
    app.MapScalarApiReference(); // /scalar
}

if (pilot == null) app.MapGet("/", () => Results.Redirect("/health"));
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapGet("/", () => Results.Redirect("/index.html"));
    app.Lifetime.ApplicationStarted.Register(() => pilot.Start(app));
}
app.MapGet("/health", () => Results.Ok(new { Demo.Status, tallyTest = azureTest, database = hasDatabase ? "configured" : "not configured" }));
app.MapGet("/health/ready", async Task<IResult> (HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.CacheControl = "no-store";
    if (!hasDatabase) return Results.Json(new { database = "not configured" }, statusCode: 503);
    var db = http.RequestServices.GetRequiredService<ErpDb>();
    try
    {
        var pending = await db.Database.GetPendingMigrationsAsync(ct);
        if (pending.Any()) return Results.Json(new { database = "migration required" }, statusCode: 503);
        var roles = await db.Roles.Select(r => r.Name).ToListAsync(ct);
        if (!Roles.All.All(name => roles.Contains(name)))
            return Results.Json(new { database = "roles missing" }, statusCode: 503);
        var empty = !await db.Users.AnyAsync(ct);
        var key = config["ERP_BOOTSTRAP_KEY"];
        return Results.Ok(new { database = "ready", setupAvailable = empty &&
            !string.IsNullOrWhiteSpace(key) && key.Length >= 32 });
    }
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
        app.Logger.LogWarning("Readiness failed ({Kind})", ex.GetType().Name);
        return Results.Json(new { database = "unavailable" }, statusCode: 503);
    }
}).RequireRateLimiting("readiness");
app.MapPost("/api/demo/quotation", (Request request) =>
{
    try { return Results.Ok(Demo.Calculate(request)); }
    catch (ArgumentOutOfRangeException)
    {
        return Results.BadRequest(new { error = "Enter 0-100,000 whole units per item and at least one unit overall." });
    }
});

if (hasDatabase)
{
    app.MapAuth();
    app.MapErp();
    app.MapMailAgent();
    app.MapBriefs();
    app.MapOrders();
    try
    {
        using var scope = app.Services.CreateScope();
        // Schema changes on a live database must be switched on deliberately.
        if (!azureTest && config.GetValue<bool>("Database:MigrateOnStartup"))
            await scope.ServiceProvider.GetRequiredService<ErpDb>().Database.MigrateAsync();
        await Auth.Seed(scope.ServiceProvider, config);
    }
    catch (Exception e)
    {
        app.Logger.LogError(e, "Database setup failed. Check the connection string and migrations.");
    }
}
else
{
    app.Map("/api/{**path}", () => Results.Problem("The database is not configured.", statusCode: 503));
}
app.Run();
