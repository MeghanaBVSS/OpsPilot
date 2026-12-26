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
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests.Intelligence;

[Collection("Local SQL Server")]
public class IntelligenceApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SqliteIntelligenceRoutes()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlite(connection).Options;
        await using var db = new OpsPilotDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await Verify(options);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task SqlServerIntelligenceRoutesRollBackSyntheticEvidence()
    {
        await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER"));
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlServer(connection).Options;
        await using var transaction = await connection.BeginTransactionAsync();
        try
        {
            await Verify(options, transaction);
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }

    private static async Task Verify(DbContextOptions<OpsPilotDbContext> options, DbTransaction? tx = null)
    {
        await using var app = ApiTestHost.Host(options, tx);
        using var client = ApiTestHost.Client(app);
        var at = new DateTime(2025, 1, 1, 12, 0, 12, 345, DateTimeKind.Utc);
        var end = at.AddMinutes(10);
        MonitoredService Service() => new()
        {
            Name = $"Phase12-Synthetic-{Guid.NewGuid():N}", IsActive = false, ServiceType = ServiceType.RestApi
        };
        var root = Service();
        var dependency = Service();
        var external = Service();
        var incident = new Incident
        {
            IncidentNumber = $"P12-{Guid.NewGuid():N}", Title = "Synthetic", DetectedAt = at, ServiceId = root.Id
        };
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
            db.AddRange(root, dependency, external, incident,
                new ServiceDependency { ServiceId = root.Id, DependsOnServiceId = dependency.Id });
            await db.SaveChangesAsync();
        }

        var marker = $"private-{Guid.NewGuid():N}";
        var logs = new List<object>();
        void Add(Guid serviceId, DateTime loggedAt, string level, string message, bool anchor = false)
            => logs.Add(new { serviceId, loggedAt, level, message = message + " " + marker,
                correlationId = anchor ? marker : null, stackTrace = marker, source = marker });

        foreach (var minute in new[] { -30, -20, -10 })
            Add(root.Id, at.AddMinutes(minute), "Information", "heartbeat");
        Add(root.Id, at.AddTicks(-1), "Error", "Order 888 failed");
        for (var i = 0; i < 6; i++)
            Add(root.Id, at.AddMinutes(i), i == 0 ? "Critical" : "Error", $"Order {i} failed", i == 0);
        Add(root.Id, at.AddMinutes(6), "Error", "SQL error 2601");
        Add(root.Id, end, "Error", "excluded boundary");
        Add(dependency.Id, at, "Critical", "dependency failure", true);
        Add(external.Id, at, "Error", "shared", true);
        Add(external.Id, at, "Error", "unrelated");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/logs/batch", new { logs })).StatusCode);

        async Task<T> Get<T>(string url)
        {
            using var response = await client.GetAsync(url);
            Assert.True(response.IsSuccessStatusCode, $"GET {url} returned {response.StatusCode}");
            var json = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(marker, json);
            return JsonSerializer.Deserialize<T>(json, Json)!;
        }

        var filter = $"?serviceId={root.Id}&fromDate={at:O}&toDate={end:O}";
        const string patterns = "/api/error-patterns";
        var page = await Get<PagedResult<ErrorPatternDto>>(patterns + filter + "&pageSize=1");
        Assert.Equal(2, page.TotalCount);
        Assert.True(page.HasNextPage);
        var pattern = Assert.Single(page.Items);
        Assert.Equal(6, pattern.Occurrences);
        Assert.Equal(LogLevel.Critical, pattern.Severity);
        Assert.Equal(at, pattern.FirstSeen);
        Assert.Equal(DateTimeKind.Utc, pattern.FirstSeen.Kind);
        Assert.Equal(at.AddMinutes(5), pattern.LastSeen);
        Assert.NotEqual(Guid.Empty, pattern.RepresentativeLogId);
        var detail = await Get<ErrorPatternDto>($"{patterns}/{pattern.PatternId}{filter}");
        Assert.Equal(pattern.RepresentativeLogId, detail.RepresentativeLogId);
        var top = await Get<PagedResult<ErrorPatternDto>>(patterns + "/top" + filter);
        Assert.Equal(pattern.PatternId, Assert.Single(top.Items).PatternId);
        var emerging = await Get<PagedResult<ErrorPatternDto>>(patterns + filter + "&emergingOnly=true&sortBy=FirstSeen");
        Assert.Equal(1, Assert.Single(emerging.Items).Occurrences);
        var critical = await Get<PagedResult<ErrorPatternDto>>(patterns + filter + "&level=Critical");
        Assert.Equal(1, Assert.Single(critical.Items).Occurrences);

        var trends = await Get<PagedResult<ErrorTrendDto>>(patterns + "/trends" + filter + "&intervalMinutes=5");
        Assert.Equal([2L, 5L], trends.Items.Select(t => t.Total));
        Assert.Equal(1, trends.Items.Last().Critical);
        var settings = $"?windowMinutes=10&baselineWindows=3&toDate={end:O}";
        var anomalies = await Get<PagedResult<AnomalyDto>>($"/api/anomalies{settings}&serviceId={root.Id}");
        var spike = Assert.Single(anomalies.Items);
        Assert.True(spike.Assessment.IsAnomaly);
        Assert.Equal(7, spike.Assessment.Observed);
        Assert.Equal(new long?[] { 0, 0, 1 }, spike.Baseline);
        var assessed = await Get<AnomalyDto>($"/api/anomalies/{root.Id}{settings}");
        Assert.Equal(spike.Assessment, assessed.Assessment);
        var sparse = await Get<AnomalyDto>($"/api/anomalies/{dependency.Id}{settings}");
        Assert.Null(sparse.Assessment.Score);

        var route = $"/api/incidents/{incident.Id}";
        const string window = "?beforeMinutes=1&afterMinutes=10";
        var evidence = await Get<IncidentEvidenceDto>(route + "/correlation" + window);
        Assert.Equal(10, evidence.Logs.TotalCount);
        Assert.Equal(4, evidence.Patterns.TotalCount);
        Assert.Equal(7, evidence.Patterns.Items.Single(x => x.PatternId == pattern.PatternId).Occurrences);
        Assert.True(Assert.Single(evidence.Logs.Items, x => x.Relation == ServiceRelation.Dependency).Observed.SharedCorrelationId);
        Assert.Single(evidence.Logs.Items, x => x.Relation == ServiceRelation.SharedCorrelationOnly);
        Assert.Contains(evidence.Logs.Items, x => x.Observed.LogId == pattern.RepresentativeLogId);
        var related = await Get<PagedResult<RankedLog>>(route + "/logs" + window + "&pageSize=2");
        Assert.Equal(2, related.Items.Count);
        var groups = await Get<PagedResult<RankedPattern>>(route + "/error-patterns" + window);
        Assert.Equal(4, groups.TotalCount);
        foreach (var url in new[] { patterns + "?pageSize=0", patterns + "/bad-id", patterns + "?level=Warning",
                     "/api/anomalies?windowMinutes=0", route + "/logs?beforeMinutes=-1" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/incidents/{Guid.NewGuid()}/correlation")).StatusCode);
    }
}
