using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;
using static OpsPilot.Tests.Security.SecurityFixture;

namespace OpsPilot.Tests.Security;

[Collection("Local SQL Server")]
public sealed class MachineTests
{
    [Fact]
    public async Task KeysAreScopedWriteOnlyRotatableAndRevocable()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        await VerifyMachine(f);
    }

    [Fact]
    public async Task ExpiredKeysAndDisabledServicesFailAuthentication()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var admin = await f.Operator();
        using var machine = f.Client();
        var response = await admin.PostAsJsonAsync($"/api/services/{f.Service.Id}/keys", new { label = "temporary" });
        machine.DefaultRequestHeaders.Add("X-Api-Key", (await Json(response)).GetProperty("apiKey").GetString());
        await f.Db.MonitoredServices.ExecuteUpdateAsync(update => update.SetProperty(s => s.IsActive, false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsync("/api/logs", null)).StatusCode);
        await f.Db.MonitoredServices.ExecuteUpdateAsync(update => update.SetProperty(s => s.IsActive, true));
        var yesterday = DateTime.UtcNow.AddDays(-1);
        await f.Db.ServiceApiKeys.ExecuteUpdateAsync(update => update.SetProperty(k => k.ExpiresAt, yesterday));
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsync("/api/logs", null)).StatusCode);
    }

    private static async Task VerifyMachine(SecurityFixture f)
    {
        using var admin = await f.Operator();
        using var machine = f.Client();
        using var viewer = await f.Operator(Roles.Viewer);
        var route = $"/api/services/{f.Service.Id}/keys";
        var request = new { label = "Synthetic service writer", lifetimeDays = 1 };
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(route, request)).StatusCode);
        var response = await admin.PostAsJsonAsync(route, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var issued = await Json(response);
        var id = issued.GetProperty("key").GetProperty("id").GetGuid();
        var raw = issued.GetProperty("apiKey").GetString()!;
        var row = await f.Db.ServiceApiKeys.AsNoTracking().SingleAsync(k => k.Id == id);
        Assert.True(row.KeyHash == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))));
        var metadata = await Json(await admin.GetAsync(route));
        Assert.False(metadata[0].TryGetProperty("apiKey", out _));
        Assert.False(metadata[0].TryGetProperty("keyHash", out _));
        var log = new { serviceId = f.Service.Id, message = "Phase 15 synthetic event", level = "Error" };
        var other = log with { serviceId = Guid.NewGuid() };
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsJsonAsync("/api/logs", log)).StatusCode);
        machine.DefaultRequestHeaders.Add("X-Api-Key", raw);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.GetAsync("/api/logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.GetAsync("/api/services")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await machine.PostAsJsonAsync("/api/logs", log)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await machine.PostAsJsonAsync("/api/logs", other)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await machine.PostAsJsonAsync("/api/logs/batch",
            new { logs = new[] { log, other } })).StatusCode);
        Assert.Equal(1, await f.Db.ApplicationLogs.CountAsync(l => l.ServiceId == f.Service.Id));
        var rotated = await admin.PostAsJsonAsync($"{route}/{id}/rotate", request);
        Assert.Equal(HttpStatusCode.Created, rotated.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsJsonAsync("/api/logs", log)).StatusCode);
        var replacement = await Json(rotated);
        machine.DefaultRequestHeaders.Remove("X-Api-Key");
        machine.DefaultRequestHeaders.Add("X-Api-Key", replacement.GetProperty("apiKey").GetString());
        Assert.Equal(HttpStatusCode.Created, (await machine.PostAsJsonAsync("/api/logs/batch",
            new { logs = new[] { log, log } })).StatusCode);
        var next = replacement.GetProperty("key").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{route}/{next}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await machine.PostAsJsonAsync("/api/logs", log)).StatusCode);
        var audit = await admin.GetAsync("/api/security/audit?pageSize=100");
        audit.EnsureSuccessStatusCode();
        var events = await audit.Content.ReadAsStringAsync();
        var leaked = new[] { raw, row.KeyHash, f.Password, admin.DefaultRequestHeaders.Authorization!.Parameter! }
            .Any(value => events.Contains(value, StringComparison.Ordinal));
        Assert.False(leaked);
        Assert.Contains("ServiceKeys.Rotate", events);
        Assert.True(await f.Db.SecurityAuditEvents.AnyAsync(a => a.ActorId == id.ToString() && a.StatusCode == 403));
    }

    [SqlServerFact, Trait("Category", "SqlServer")]
    public async Task SqlServerSecurityEndpointsRollBackSyntheticPrincipalsAndLogs()
    {
        await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER"));
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlServer(connection).Options;
        await using var tx = await connection.BeginTransactionAsync();
        try
        {
            await using var f = new SecurityFixture(options, tx);
            await f.SeedAsync();
            await SessionTests.Rotation(f);
            await VerifyMachine(f);
        }
        finally { await tx.RollbackAsync(); }
    }
}
