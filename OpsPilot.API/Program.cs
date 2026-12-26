
using OpsPilot.Infrastructure.Incidents;
using OpsPilot.Infrastructure.Copilot;
using OpsPilot.Application.Services.Copilot;
using OpsPilot.Infrastructure.RootCause;
using OpsPilot.Application.Services.RootCause;
using OpsPilot.Infrastructure.Dependencies;
using OpsPilot.Infrastructure.Intelligence;
using OpsPilot.Infrastructure.Logs;
using OpsPilot.Infrastructure.Monitoring;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OpsPilot.API.Middleware;
using OpsPilot.API.Security;
using OpsPilot.API.Realtime;
using OpsPilot.Application.Realtime;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.Repositories;

var container = Environment.GetEnvironmentVariable("OPSPILOT_CONTAINER") == "1";
if (args is ["--migrate-container"])
{
    if (!container) throw new InvalidOperationException("Container migration mode is disabled.");
    await ContainerDatabase.MigrateAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
var browserOrigin = container ? "https://127.0.0.1:8443" : "https://localhost:4200";
if (container && !builder.Environment.IsProduction())
    throw new InvalidOperationException("The container gateway requires Production mode.");
builder.Services.AddApiSecurity(builder.Configuration);
// WebSocket upgrade URLs may contain bearer tokens. Disable URL-level request tracing.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore.Http.Connections", LogLevel.Warning);
builder.Services.AddSignalR();
builder.Services.AddSingleton<Subscribers>();
builder.Services.AddSingleton<OperationsQueue>();
builder.Services.AddSingleton<IOperationsPublisher>(sp => sp.GetRequiredService<OperationsQueue>());
builder.Services.AddHostedService<OperationsFeed>();

// Controllers and JSON configuration
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter());
    });

// OpenAPI documentation
builder.Services.AddOpenApi();

// SQL Server
builder.Services.AddDbContext<OpsPilotDbContext>(options =>
    options.UseSqlServer(
        container ? ContainerDatabase.RuntimeConnection() : builder.Configuration.GetConnectionString(
            "DefaultConnection")
        ?? throw new InvalidOperationException(
            "Database connection string is missing.")));

// Repository dependency injection
builder.Services.AddScoped<
    IMonitoredServiceRepository,
    MonitoredServiceRepository>();

// Application service dependency injection
builder.Services.AddScoped<
    IMonitoredServiceManager,
    MonitoredServiceManager>();

// HTTP Health Check Engine
builder.Services.AddHttpClient<
    IHealthCheckExecutor,
    HttpHealthCheckExecutor>(client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
    if (container)
        client.BaseAddress = new Uri("http://simulator:17001/");
    else if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Demo:SimulatorEnabled"))
        client.BaseAddress = new Uri("http://localhost:17001/");
})
.ConfigurePrimaryHttpMessageHandler(() =>
    new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    });

// Background Monitoring Worker
builder.Services.AddHostedService<HealthMonitoringWorker>();

// Incident Processing Engine
builder.Services.AddScoped<
    IIncidentProcessor,
    IncidentProcessor>();

// Incident Management
builder.Services.AddScoped<
    IIncidentManager,
    IncidentManager>();

// Centralized Log Management
builder.Services.AddScoped<
    ILogManager,
    LogManager>();

builder.Services.AddScoped<IDependencyManager, DependencyManager>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IWorkspace, Workspace>();
builder.Services.AddHttpClient("LocalSimulator", client =>
{
    client.BaseAddress = new Uri("http://localhost:17001/simulation/");
    client.Timeout = TimeSpan.FromSeconds(4);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false, UseProxy = false, UseCookies = false
});
builder.Services.AddScoped<IErrorAnalytics, ErrorAnalytics>();
builder.Services.AddScoped<IAnomalyManager, AnomalyManager>();
builder.Services.AddScoped<IIncidentCorrelation, IncidentCorrelation>();
builder.Services.AddScoped<PatternBackfill>();
builder.Services.AddHostedService<PatternWorker>();

var rootCause = builder.Configuration.GetSection("RootCause").Get<RootCauseOptions>() ?? new();
rootCause.Validate();
builder.Services.AddSingleton(rootCause);
builder.Services.AddSingleton<RootCauseEngine>();
builder.Services.AddScoped<EvidenceReader>();
builder.Services.AddScoped<IRootCauseManager, RootCauseManager>();
builder.Services.AddScoped<RootCauseSchedule>();
builder.Services.AddHostedService<RootCauseWorker>();

var copilot = builder.Configuration.GetSection("Copilot").Get<CopilotOptions>() ?? new();
copilot.Validate();
builder.Services.AddSingleton(copilot);
builder.Services.AddScoped<LocalCopilotFilter>();
builder.Services.AddScoped<IncidentContextReader>();
builder.Services.AddScoped<ICopilotManager, CopilotManager>();
builder.Services.AddHttpClient("Copilot", client => client.Timeout = Timeout.InfiniteTimeSpan)
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddScoped<ICopilotProvider>(sp =>
{
    if (copilot.Provider == "Mock") return new MockCopilotProvider();
    return new OpenAiCompatibleProvider(sp.GetRequiredService<IHttpClientFactory>().CreateClient("Copilot"),
        copilot, () => Environment.GetEnvironmentVariable("OPSPILOT_COPILOT_API_KEY"));
});

// Angular CORS policy
builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularClient", policy =>
    {
        policy.WithOrigins(browserOrigin)
            .AllowCredentials()
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

// Run one bounded deployment backfill without starting the API or either hosted worker.
if (args is ["--backfill-error-patterns"])
{
    await using var scope = app.Services.CreateAsyncScope();
    var backfill = scope.ServiceProvider.GetRequiredService<PatternBackfill>();
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
    var processed = await backfill.ProcessAsync(100, timeout.Token);
    Console.WriteLine($"Fingerprints updated = {processed}");
    return;
}

// Global exception handling
_ = app.Services.GetRequiredService<AccessTokens>();
app.UseRouting();
app.UseMiddleware<SecurityAuditMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// A launch profile with no HTTPS port must not silently accept plaintext credentials.
app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    await next();
});
app.UseCors("AngularClient");
app.UseRateLimiter();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments(OperationsHub.Route) &&
        context.Request.Headers.TryGetValue("Origin", out var origin) && origin != browserOrigin)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});
// Make WebSocket upgrade detection available to the JWT bearer handler.
app.UseWebSockets();
app.UseAuthentication();
app.UseAuthorization();

if (container)
{
    // A restarted container must also refuse to serve an outdated schema.
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
    if ((await db.Database.GetPendingMigrationsAsync()).Any())
        throw new InvalidOperationException("Run the container migration job first.");

    app.MapGet("/ready", async (OpsPilotDbContext database, CancellationToken token) =>
        await database.Database.CanConnectAsync(token) ? Results.Ok() : Results.StatusCode(503))
        .AllowAnonymous();
}

app.MapControllers();
app.MapHub<OperationsHub>(OperationsHub.Route, options => options.CloseOnAuthenticationExpiration = true)
    .RequireAuthorization(Policies.Read);

app.Run();
