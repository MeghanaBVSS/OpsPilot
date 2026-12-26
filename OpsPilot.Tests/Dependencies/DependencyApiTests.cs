using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using static OpsPilot.Tests.ApiTestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OpsPilot.API.Controllers;
using OpsPilot.Application.DTOs.Dependencies;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests.Dependencies;

[Collection("Local SQL Server")]
public class DependencyApiTests
{
    private const string Url = "/api/dependencies";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class ReadCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }

    private static async Task<DbContextOptions<OpsPilotDbContext>> InitializeSqlite(
        SqliteConnection connection, ReadCounter counter)
    {
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseSqlite(connection).AddInterceptors(counter).Options;
        await using var db = new OpsPilotDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return options;
    }

    private static MonitoredService Synthetic(string role) => new()
    {
        Name = $"Phase11-Synthetic-{role}-{Guid.NewGuid():N}",
        Environment = "Phase11Test",
        ServiceType = ServiceType.RestApi,
        IsActive = false,
        Status = ServiceStatus.Operational,
        LastCheckedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task EmptyGraphAndUnknownIdsAreHandled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        var options = await InitializeSqlite(connection, new ReadCounter());
        await using var app = Host(options);
        using var client = Client(app);
        var graph = await client.GetFromJsonAsync<DependencyGraphDto>($"{Url}/graph", Json);
        Assert.NotNull(graph);
        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Edges);
        Assert.False(graph.HasCycle);
        Assert.Empty((await client.GetFromJsonAsync<DependencyDto[]>(Url))!);
        foreach (var id in new[] { "invalid", Guid.Empty.ToString(), Guid.NewGuid().ToString() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Url}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/services/{id}/chains")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/services/{id}/blast-radius")).StatusCode);
        }
    }

    [Fact]
    public async Task ExistingCycleCanBeReadAndRepaired()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        var options = await InitializeSqlite(connection, new ReadCounter());
        await using var app = Host(options);
        using var client = Client(app);
        var a = Synthetic("A");
        var b = Synthetic("B");
        var reverse = new ServiceDependency { ServiceId = b.Id, DependsOnServiceId = a.Id };
        await using (var db = new OpsPilotDbContext(options))
        {
            db.AddRange(a, b, reverse, new ServiceDependency { ServiceId = a.Id, DependsOnServiceId = b.Id });
            await db.SaveChangesAsync();
        }
        Assert.True((await client.GetFromJsonAsync<DependencyGraphDto>($"{Url}/graph", Json))!.HasCycle);
        var radius = await client.GetFromJsonAsync<BlastRadiusDto>($"{Url}/services/{a.Id}/blast-radius", Json);
        Assert.Equal(b.Id, Assert.Single(radius!.PotentiallyImpactedServices).Service.Id);
        var steps = await client.GetFromJsonAsync<DependencyStepDto[]>($"{Url}/services/{a.Id}/chains", Json);
        Assert.Equal(2, steps!.Length);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Url}/{reverse.Id}")).StatusCode);
        Assert.False((await client.GetFromJsonAsync<DependencyGraphDto>($"{Url}/graph", Json))!.HasCycle);
    }

    [Fact]
    public async Task EndpointsSupportDiamondAndRejectInvalidWrites()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        var counter = new ReadCounter();
        var options = await InitializeSqlite(connection, counter);
        await using var app = Host(options);
        await VerifyEndpoints(app, counter);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task SqlServerEndpointsUseOnlySyntheticRowsAndRollBack()
    {
        await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER"));
        await connection.OpenAsync();
        var counter = new ReadCounter();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseSqlServer(connection).AddInterceptors(counter).Options;
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            await using var app = Host(options, transaction);
            await VerifyEndpoints(app, counter);
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }

    private static async Task VerifyEndpoints(WebApplicationFactory<DependenciesController> app, ReadCounter counter)
    {
        using var client = Client(app);
        var a = Synthetic("Gateway");
        var b = Synthetic("Orders");
        var c = Synthetic("Billing");
        var d = Synthetic("Database");
        var isolated = Synthetic("Isolated");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
            db.AddRange(a, b, c, d, isolated);
            await db.SaveChangesAsync();
        }

        Task<HttpResponseMessage> Post(Guid serviceId, Guid dependsOnServiceId) =>
            client.PostAsJsonAsync(Url, new { serviceId, dependsOnServiceId });

        var created = await client.PostAsJsonAsync(Url, new
        {
            serviceId = a.Id, dependsOnServiceId = b.Id, isCritical = false, description = "  optional  "
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var edge = await created.Content.ReadFromJsonAsync<DependencyDto>();
        Assert.NotNull(edge);
        Assert.Equal(a.Id, edge.ServiceId);
        Assert.Equal(b.Id, edge.DependsOnServiceId);
        Assert.False(edge.IsCritical);
        Assert.Equal("optional", edge.Description);
        Assert.NotNull(created.Headers.Location);
        Assert.Equal(edge, await client.GetFromJsonAsync<DependencyDto>(created.Headers.Location));

        Assert.Equal(HttpStatusCode.Created, (await Post(a.Id, c.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post(b.Id, d.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post(c.Id, d.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(a.Id, a.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Guid.Empty, b.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(a.Id, Guid.Empty)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(Guid.NewGuid(), b.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(a.Id, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(a.Id, b.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(b.Id, a.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(d.Id, a.Id)).StatusCode);

        var ids = new[] { a.Id, b.Id, c.Id, d.Id, isolated.Id };
        var all = await client.GetFromJsonAsync<DependencyDto[]>(Url);
        Assert.Equal(4, all!.Count(e => ids.Contains(e.ServiceId)));
        var before = counter.Count;
        var graph = await client.GetFromJsonAsync<DependencyGraphDto>($"{Url}/graph", Json);
        Assert.Equal(2, counter.Count - before);
        Assert.NotNull(graph);
        Assert.Equal(5, graph.Nodes.Count(n => ids.Contains(n.Id)));
        Assert.Contains(edge, graph.Edges);

        before = counter.Count;
        var steps = await client.GetFromJsonAsync<DependencyStepDto[]>($"{Url}/services/{a.Id}/chains", Json);
        Assert.Equal(2, counter.Count - before);
        Assert.Equal(4, steps!.Length);
        Assert.Equal(a.Id, steps[0].Service.Id);
        Assert.Equal(d.Id, steps[2].Service.Id);
        Assert.Equal(steps[1].Service.Id, steps[2].ParentServiceId);
        Assert.Equal(2, steps[2].Depth);

        before = counter.Count;
        var radius = await client.GetFromJsonAsync<BlastRadiusDto>($"{Url}/services/{d.Id}/blast-radius", Json);
        Assert.Equal(2, counter.Count - before);
        Assert.NotNull(radius);
        Assert.Equal(d.Id, radius.FailedService.Id);
        Assert.Equal(ServiceStatus.Operational, radius.FailedService.ObservedStatus);
        Assert.Equal(DateTimeKind.Utc, radius.FailedService.LastCheckedAt!.Value.Kind);
        Assert.Equal(2, radius.DirectImpactCount);
        Assert.Equal(1, radius.IndirectImpactCount);
        Assert.Equal(2, radius.MaxDepth);
        var gateway = Assert.Single(radius.PotentiallyImpactedServices, i => i.Service.Id == a.Id);
        Assert.Equal(2, gateway.Depth);
        Assert.Equal([a.Id, steps[1].Service.Id, d.Id], gateway.ShortestDependencyPath);
        Assert.DoesNotContain(radius.PotentiallyImpactedServices, i => i.Service.Id == isolated.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Url}/{edge.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{edge.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Url}/{edge.Id}")).StatusCode);
        var after = await client.GetFromJsonAsync<BlastRadiusDto>($"{Url}/services/{b.Id}/blast-radius", Json);
        Assert.Empty(after!.PotentiallyImpactedServices);
    }
}

