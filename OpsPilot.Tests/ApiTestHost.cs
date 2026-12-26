using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpsPilot.API.Controllers;
using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using System.Security.Claims;
using System.Security.Cryptography;
using OpsPilot.Infrastructure.Monitoring;
using OpsPilot.Infrastructure.Intelligence;
using OpsPilot.Infrastructure.RootCause;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests;

internal static class ApiTestHost
{
    internal static WebApplicationFactory<DependenciesController> Host(
        DbContextOptions<OpsPilotDbContext> options, DbTransaction? transaction = null, bool testOperator = true)
        => new WebApplicationFactory<DependenciesController>().WithWebHostBuilder(host =>
            host.UseSetting("Security:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))
                .ConfigureLogging(logging => logging.ClearProviders().AddConsole())
                .ConfigureServices(services =>
                {
                    services.Remove(services.Single(d => d.ImplementationType == typeof(IdentityBootstrap)));
                    // Pre-security regression tests run as an operator. Security tests exercise real bearer validation.
                    if (testOperator)
                        services.PostConfigure<JwtBearerOptions>("Bearer", options =>
                            options.Events.OnMessageReceived = context =>
                            {
                                context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                                    [new Claim("sub", "test-admin"), new Claim("role", "Administrator")],
                                    "Bearer", "sub", "role"));
                                context.Success();
                                return Task.CompletedTask;
                            });
                    services.Remove(services.Single(d => d.ImplementationType == typeof(PatternWorker)));
                    services.Remove(services.Single(d => d.ImplementationType == typeof(RootCauseWorker)));
                    services.Remove(services.Single(d => d.ServiceType == typeof(IHostedService)
                        && d.ImplementationType == typeof(HealthMonitoringWorker)));
                    services.RemoveAll<OpsPilotDbContext>();
                    services.AddScoped(_ =>
                    {
                        var db = new OpsPilotDbContext(options);
                        if (transaction != null) db.Database.UseTransaction(transaction);
                        return db;
                    });
                }));

    internal static HttpClient Client(WebApplicationFactory<DependenciesController> app)
        => app.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
}
