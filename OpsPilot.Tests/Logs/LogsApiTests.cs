using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpsPilot.API.Controllers;
using OpsPilot.Application.DTOs.Logs;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests.Logs;

public sealed class LogsApiTests : IDisposable
{
    private const string Route = "/api/logs";
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly WebApplicationFactory<DependenciesController> _factory;
    private readonly HttpClient _client;
    private readonly Guid _orders = Guid.NewGuid();
    private readonly Guid _billing = Guid.NewGuid();

    public LogsApiTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlite(_connection).Options;
        _factory = ApiTestHost.Host(options);
        _client = ApiTestHost.Client(_factory);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
        Assert.True(db.Database.IsSqlite());
        db.Database.EnsureCreated();
        db.MonitoredServices.AddRange(
            new MonitoredService { Id = _orders, Name = "Orders" },
            new MonitoredService { Id = _billing, Name = "Billing" });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task CreatedLocationReturnsNormalizedLogWithUtcTimestamp()
    {
        var response = await _client.PostAsJsonAsync(Route, new
        {
            serviceId = _orders, level = "Error", message = "  timeout  ",
            source = " worker ", exception = " TimeoutException ", stackTrace = " at Send ",
            traceId = " trace ", correlationId = "  ", metadataJson = """{"attempt":2}""",
            loggedAt = "2025-01-01T05:30:00+05:30"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal($"{Route}/{created.GetProperty("id").GetGuid()}", location.AbsolutePath,
            ignoreCase: true);
        var log = await _client.GetFromJsonAsync<JsonElement>(location);
        Assert.Equal(created.GetRawText(), log.GetRawText());
        Assert.Equal("Orders", log.GetProperty("serviceName").GetString());
        Assert.Equal("Error", log.GetProperty("level").GetString());
        Assert.Equal("timeout", log.GetProperty("message").GetString());
        Assert.Equal("worker", log.GetProperty("source").GetString());
        Assert.Equal("TimeoutException", log.GetProperty("exception").GetString());
        Assert.Equal("at Send", log.GetProperty("stackTrace").GetString());
        Assert.Equal("trace", log.GetProperty("traceId").GetString());
        Assert.Equal(JsonValueKind.Null, log.GetProperty("correlationId").ValueKind);
        Assert.Equal("""{"attempt":2}""", log.GetProperty("metadataJson").GetString());
        Assert.Equal("2025-01-01T00:00:00Z", log.GetProperty("loggedAt").GetString());
    }

    private async Task<LogStatisticsDto> Statistics() =>
        (await _client.GetFromJsonAsync<LogStatisticsDto>($"{Route}/statistics"))!;

    [Fact]
    public async Task InvalidInputsLeaveStorageEmpty()
    {
        var valid = new { serviceId = _orders, level = "Information", message = "ok" };
        object[] invalid =
        [
            new { serviceId = Guid.Empty, level = 1, message = "ok" },
            new { serviceId = Guid.NewGuid(), level = 1, message = "ok" },
            new { serviceId = _orders, message = "ok" },
            new { serviceId = _orders, level = 99, message = "ok" },
            new { serviceId = _orders, level = 1, message = " " },
            new { serviceId = _orders, level = 1, message = new string('x', 4001) },
            new { serviceId = _orders, level = 1, message = "x", metadataJson = "{" },
            new { serviceId = _orders, level = 1, message = "x", metadataJson = "[]" },
            new { serviceId = _orders, level = 1, message = "x", loggedAt = DateTime.UtcNow.AddHours(1) }
        ];
        foreach (var entry in invalid)
        {
            var single = await _client.PostAsJsonAsync(Route, entry);
            Assert.Equal(HttpStatusCode.BadRequest, single.StatusCode);
            var batch = await _client.PostAsJsonAsync($"{Route}/batch", new { logs = new[] { valid, entry } });
            Assert.Equal(HttpStatusCode.BadRequest, batch.StatusCode);
        }
        var stats = await Statistics();
        Assert.Equal(0, stats.TotalLogs);
        Assert.Equal(0, stats.ErrorRatePercentage);
    }

    [Theory]
    [InlineData(0, HttpStatusCode.BadRequest)]
    [InlineData(500, HttpStatusCode.Created)]
    [InlineData(501, HttpStatusCode.BadRequest)]
    public async Task BatchEnforcesSizeLimits(int count, HttpStatusCode expected)
    {
        var item = new { serviceId = _orders, level = "Debug", message = "ok" };
        var response = await _client.PostAsJsonAsync($"{Route}/batch",
            new { logs = Enumerable.Repeat(item, count) });
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.Created ? count : 0, (await Statistics()).TotalLogs);
    }

    [Fact]
    public async Task BatchSupportsCrossServiceCorrelationFiltersAndStatistics()
    {
        var now = DateTime.UtcNow;
        var logs = new object[]
        {
            new { serviceId = _billing, level = "Critical", message = "failed", correlationId = "abc",
                traceId = "t", source = "worker", exception = "Timeout", loggedAt = now.AddMinutes(-5) },
            new { serviceId = _orders, level = "Information", message = "started",
                correlationId = "abc", loggedAt = now.AddHours(-2) },
            new { serviceId = _orders, level = "Error", message = "unrelated",
                correlationId = "xyz", loggedAt = now.AddDays(-2) }
        };
        var response = await _client.PostAsJsonAsync($"{Route}/batch", new { logs });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(3, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ingestedCount").GetInt32());

        var page = await _client.GetFromJsonAsync<JsonElement>($"{Route}/correlation/abc?pageSize=1");
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.True(page.GetProperty("hasNextPage").GetBoolean());
        Assert.Equal("started", page.GetProperty("items")[0].GetProperty("message").GetString());
        var second = await _client.GetFromJsonAsync<JsonElement>($"{Route}/correlation/abc?pageSize=1&pageNumber=2");
        Assert.Equal("failed", second.GetProperty("items")[0].GetProperty("message").GetString());

        var filtered = await _client.GetFromJsonAsync<JsonElement>(
            $"{Route}?serviceId={_billing}&minimumLevel=Error&source=worker&traceId=t" +
            "&correlationId=abc&hasException=true&search=Timeout" +
            $"&fromDate={now.AddMinutes(-5):O}&toDate={now:O}");
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());
        Assert.Equal("Billing", filtered.GetProperty("items")[0].GetProperty("serviceName").GetString());

        var stats = await Statistics();
        Assert.Equal(3, stats.TotalLogs);
        Assert.Equal(1, stats.InformationLogs);
        Assert.Equal(1, stats.ErrorLogs);
        Assert.Equal(1, stats.CriticalLogs);
        Assert.Equal(1, stats.LogsWithExceptions);
        Assert.Equal(1, stats.LogsLastHour);
        Assert.Equal(2, stats.LogsLast24Hours);
        Assert.Equal(2, stats.UniqueServices);
        Assert.Equal(2, stats.UniqueCorrelationIds);
        Assert.Equal(66.67, stats.ErrorRatePercentage);
    }

    [Fact]
    public async Task MissingLogsAndInvalidFiltersReturnClientErrors()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Route}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Route}?level=99")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client.GetAsync($"{Route}?fromDate=2025-01-02&toDate=2025-01-01")).StatusCode);
    }
}

