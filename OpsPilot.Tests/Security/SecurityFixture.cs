using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpsPilot.API.Controllers;
using OpsPilot.API.Security;
using OpsPilot.Application.Security;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.Security;

namespace OpsPilot.Tests.Security;

internal sealed class SecurityFixture : IAsyncDisposable
{
    private sealed class Loopback : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, invoke) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                await invoke();
            });
            next(app);
        };
    }

    private readonly SqliteConnection? anchor;
    private readonly WebApplicationFactory<DependenciesController> baseApp;
    private readonly WebApplicationFactory<DependenciesController> app;
    private readonly IServiceScope scope;
    public OpsPilotDbContext Db { get; }
    public IServiceProvider Services => scope.ServiceProvider;
    public string Email { get; } = $"phase15-{Guid.NewGuid():N}@example.org";
    public string Password { get; } = NewPassword();
    public static string NewPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "Aa!9";
    public MonitoredService Service { get; } = new() { Name = $"Phase15-{Guid.NewGuid():N}" };
    public Incident Incident { get; } = new()
    {
        IncidentNumber = $"P15-{Guid.NewGuid():N}", Title = "Synthetic incident", Description = "private evidence"
    };

    public SecurityFixture(DbContextOptions<OpsPilotDbContext>? options = null, DbTransaction? transaction = null)
    {
        if (options == null)
        {
            var connection = $"Data Source=phase15-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
            anchor = new SqliteConnection(connection);
            anchor.Open();
            options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlite(connection).Options;
        }
        baseApp = ApiTestHost.Host(options, transaction, testOperator: false);
        app = baseApp.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new Loopback()))
                .ConfigureLogging(logging => logging.ClearProviders()));
        scope = app.Services.CreateScope();
        Db = Services.GetRequiredService<OpsPilotDbContext>();
        if (anchor != null) Db.Database.EnsureCreated();
    }

    public async Task SeedAsync()
    {
        var bootstrap = new IdentityBootstrap(Services.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:AdminEmail"] = anchor == null ? null : Email,
                ["Security:AdminPassword"] = anchor == null ? null : Password
            }).Build());
        await bootstrap.StartAsync(default);
        await bootstrap.StartAsync(default);
        if (anchor == null)
            await Services.GetRequiredService<IAccounts>().CreateAsync(new CreateUser
            {
                DisplayName = "Synthetic admin", Email = Email, Password = Password, Roles = [Roles.Administrator]
            }, default);
        Incident.ServiceId = Service.Id;
        Db.MonitoredServices.Add(Service);
        Db.Incidents.Add(Incident);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    public HttpClient Client() => app.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false
    });

    public static async Task Csrf(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("X-CSRF-Token", (await Json(response)).GetProperty("token").GetString());
        client.DefaultRequestHeaders.Add("Cookie", Cookie(response, "Csrf"));
    }

    public static string Cookie(HttpResponseMessage response, string purpose) => response.Headers.GetValues("Set-Cookie")
        .Single(c => c.StartsWith("__Host-OpsPilot-" + purpose + "=", StringComparison.Ordinal)).Split(';')[0];

    public static async Task<JsonElement> Json(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>();

    public async Task<HttpResponseMessage> Login(HttpClient client, string? email = null, string? password = null)
    {
        if (!client.DefaultRequestHeaders.Contains("X-CSRF-Token")) await Csrf(client);
        return await client.PostAsJsonAsync("/api/auth/login", new { email = email ?? Email, password = password ?? Password });
    }

    public async Task<HttpClient> Operator(string? role = null)
    {
        using var login = Client();
        var email = Email;
        if (role != null)
        {
            email = $"phase15-{Guid.NewGuid():N}@example.org";
            await Services.GetRequiredService<IAccounts>().CreateAsync(new CreateUser
            {
                Email = email, DisplayName = role, Roles = [role], Password = Password
            }, default);
        }
        var response = await Login(login, email);
        response.EnsureSuccessStatusCode();
        var client = Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await Json(response)).GetProperty("accessToken").GetString());
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        scope.Dispose();
        await app.DisposeAsync();
        await baseApp.DisposeAsync();
        if (anchor != null) await anchor.DisposeAsync();
    }
}
