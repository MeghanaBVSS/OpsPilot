using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.RootCause;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.RootCause;

namespace OpsPilot.Tests.RootCause;

[Collection("Local SQL Server")]
public class RootCauseApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task SqliteDemo()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlite(connection).Options;
        await using var db = new OpsPilotDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await Demo(options);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task SqlServerDemo()
    {
        await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER"));
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlServer(connection).Options;
        await using var tx = await connection.BeginTransactionAsync();
        try { await Demo(options, tx); }
        finally { await tx.RollbackAsync(); }
    }

    private static async Task Demo(DbContextOptions<OpsPilotDbContext> options, DbTransaction? tx = null)
    {
        await using var app = ApiTestHost.Host(options, tx);
        using var client = ApiTestHost.Client(app);
        var at = DateTime.UtcNow.AddMinutes(-3);
        var marker = $"redaction-test-{Guid.NewGuid():N}";
        MonitoredService Service(string role) => new()
        {
            Name = $"Phase13-Synthetic-{role}-{Guid.NewGuid():N}", Environment = "Test",
            IsActive = false, ServiceType = role == "Database" ? ServiceType.Database : ServiceType.RestApi,
            CreatedAt = at.AddHours(-2)
        };
        Incident NewIncident(Guid serviceId) => new()
        {
            IncidentNumber = $"P13-{Guid.NewGuid():N}", ServiceId = serviceId,
            DetectedAt = at, CreatedAt = at, Title = marker
        };
        ServiceDependency Edge(Guid a, Guid b) => new()
            { ServiceId = a, DependsOnServiceId = b, CreatedAt = at.AddHours(-1) };
        HealthCheck Failure(Guid serviceId, int minutes) => new()
        {
            ServiceId = serviceId, IsSuccessful = false, Status = ServiceStatus.Down,
            CheckedAt = at.AddMinutes(minutes), CreatedAt = at.AddMinutes(minutes), ErrorMessage = marker
        };

        var gateway = Service("Gateway");
        var orders = Service("Orders");
        var billing = Service("Billing");
        var database = Service("Database");
        var quiet = Service("NoTelemetry");
        var incident = NewIncident(gateway.Id);
        var sparse = NewIncident(quiet.Id);
        var timeline = new IncidentTimeline { IncidentId = incident.Id, OccurredAt = at, CreatedAt = at,
            EventType = "INCIDENT_CREATED", Description = marker };
        var dbFailure = Failure(database.Id, -6);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
        db.AddRange(gateway, orders, billing, database, quiet, incident, sparse, timeline,
            Edge(gateway.Id, orders.Id), Edge(gateway.Id, billing.Id), Edge(orders.Id, database.Id),
            Edge(billing.Id, database.Id), dbFailure, Failure(orders.Id, -3), Failure(billing.Id, -2),
            Failure(gateway.Id, 0));
        await db.SaveChangesAsync();

        var logs = new List<object>();
        foreach (var minute in new[] { -70, -55, -40, -25 })
            logs.Add(new { serviceId = database.Id, level = "Information", message = "Heartbeat", loggedAt = at.AddMinutes(minute) });
        logs.Add(new { serviceId = gateway.Id, level = "Information", message = "Request", correlationId = marker, loggedAt = at.AddMinutes(-5) });
        for (var n = 0; n < 8; n++)
            logs.Add(new
            {
                serviceId = database.Id, level = n == 0 ? "Critical" : "Error",
                message = $"Order {100+n} database timeout", exception = $"TimeoutException: {marker}",
                correlationId = marker, loggedAt = at.AddMinutes(-6).AddSeconds(n), source = marker,
                metadataJson = n == 0 ? JsonSerializer.Serialize(new { component = marker }) : null
            });
        var batch = await client.PostAsJsonAsync("/api/logs/batch", new { logs });
        Assert.Equal(HttpStatusCode.Created, batch.StatusCode);

        var cutoff = DateTime.UtcNow;
        var late = Failure(database.Id, -10);
        late.CreatedAt = cutoff.AddTicks(1);
        var future = Failure(database.Id, 4);
        future.CreatedAt = at;
        var lateEdge = Edge(gateway.Id, quiet.Id);
        lateEdge.CreatedAt = cutoff.AddTicks(1);
        var recovery = new IncidentTimeline { IncidentId = incident.Id, CreatedAt = cutoff.AddTicks(1),
            EventType = "SERVICE_RECOVERED", Description = marker, OccurredAt = at.AddMinutes(1) };
        var delayedLog = new ApplicationLog { ServiceId = database.Id, Level = LogLevel.Critical,
            Message = marker, LoggedAt = at.AddMinutes(-8), CreatedAt = cutoff.AddTicks(1) };
        db.AddRange(late, future, recovery, lateEdge, delayedLog);
        database.Status = ServiceStatus.Operational;
        database.LastCheckedAt = at.AddMinutes(1);
        database.UpdatedAt = cutoff.AddTicks(1);
        await db.SaveChangesAsync();

        static string Route(Guid id) => $"/api/incidents/{id}/root-cause";
        var url = Route(incident.Id);
        var args = new { evidenceCutoff = cutoff };
        async Task<AnalysisResult> Parse(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(marker, body);
            Assert.DoesNotContain("database timeout", body);
            return JsonSerializer.Deserialize<AnalysisResult>(body, Json)!;
        }

        var schedule = scope.ServiceProvider.GetRequiredService<RootCauseSchedule>();
        var due = await schedule.DueAsync([], default);
        if (tx == null) Assert.Contains(incident.Id, due);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url + "/latest")).StatusCode);
        var response = await client.PostAsJsonAsync(url + "/analyze", args);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await Parse(response);
        Assert.NotNull(response.Headers.Location);
        Assert.Equal(result.AnalysisId, (await Parse(await client.GetAsync(response.Headers.Location))).AnalysisId);
        Assert.Equal(cutoff, result.EvidenceCutoff);
        Assert.Equal(database.Id, result.Findings.SuspectedServiceId);
        var winner = result.Findings.Candidates[0];
        Assert.True(winner.CommonDependency);
        Assert.True(winner.Anomaly.IsAnomaly);
        Assert.Equal(8, winner.Anomaly.Observed);
        Assert.Equal(8, Assert.Single(winner.Patterns).Occurrences);
        Assert.All(winner.CorrelatedLogs, log => Assert.True(log.Observed.SharedCorrelationId));
        Assert.Equal(100m, winner.Score.Total);
        Assert.Equal(100m, winner.Score.CoveragePercent);
        Assert.Equal(2, winner.DirectImpact);
        Assert.Equal(1, winner.IndirectImpact);
        Assert.All(winner.Impact, i => Assert.True(i.PossibleCascade));
        Assert.Equal(dbFailure.Id, result.Findings.ObservedFailures[0].HealthCheckId);
        Assert.Single(result.Findings.UnverifiedHypotheses);
        Assert.Null(winner.Service.Status);
        Assert.Equal(timeline.Id, Assert.Single(result.Evidence.Timeline).Id);
        Assert.DoesNotContain(result.Evidence.Logs, x => x.Id == delayedLog.Id);
        Assert.DoesNotContain(result.Evidence.Checks, x => x.Id == late.Id || x.Id == future.Id);
        Assert.DoesNotContain(result.Evidence.Edges, x => x.Id == lateEdge.Id);

        var repeated = await client.PostAsJsonAsync(url + "/analyze", args);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(result.AnalysisId, (await Parse(repeated)).AnalysisId);
        Assert.DoesNotContain(incident.Id, await schedule.DueAsync([], default));

        var empty = await client.PostAsJsonAsync(Route(sparse.Id) + "/analyze", args);
        Assert.Equal(HttpStatusCode.Created, empty.StatusCode);
        var unknown = await Parse(empty);
        Assert.True(unknown.Findings.Inconclusive);
        Assert.Null(unknown.Findings.SuspectedServiceId);
        Assert.Equal(0, Assert.Single(unknown.Findings.Candidates).Score.Total);

        var newer = await client.PostAsync(url + "/analyze", null);
        Assert.Equal(HttpStatusCode.Created, newer.StatusCode);
        var updated = await Parse(newer);
        Assert.Contains(updated.Evidence.Logs, x => x.Id == delayedLog.Id);
        Assert.Contains(updated.Evidence.Checks, x => x.Id == late.Id);
        Assert.Equal(updated.AnalysisId, (await Parse(await client.GetAsync(url + "/latest"))).AnalysisId);
        var history = await client.GetFromJsonAsync<PagedResult<AnalysisSummary>>(url + "/history?pageSize=1&pageNumber=2", Json);
        Assert.Equal(2, history!.TotalCount);
        Assert.Equal(result.AnalysisId, Assert.Single(history.Items).AnalysisId);
        Assert.DoesNotContain((await Parse(await client.GetAsync(response.Headers.Location))).Evidence.Logs, x => x.Id == delayedLog.Id);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(url + "/analyze", null)).StatusCode);
        var persisted = await db.RootCauseAnalyses.Where(x => x.IncidentId == incident.Id).ToListAsync();
        Assert.Equal(2, persisted.Count);
        Assert.All(persisted, x => Assert.DoesNotContain(marker, x.EvidenceJson));
        Assert.All(persisted, x => Assert.False(x.IsVerified || x.IsAiGenerated));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(url + "/history?pageSize=0")).StatusCode);
        foreach (var invalid in new object[] { new { beforeMinutes = 0 }, new { afterMinutes = 121 },
            new { evidenceCutoff = at.AddDays(-1) }, new { evidenceCutoff = DateTime.UtcNow.AddDays(1) } })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url + "/analyze", invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Route(Guid.NewGuid()) + "/analyze", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/root-cause/{Guid.NewGuid()}")).StatusCode);
    }
}
