using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsPilot.API.Realtime;
using OpsPilot.Application.Realtime;
using OpsPilot.Application.Security;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Tests.Security;

namespace OpsPilot.Tests.Realtime;

public class OperationsTests
{
    [Fact]
    public async Task NegotiationRequiresValidActiveOperatorAndTrustedBrowserOrigin()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        const string path = OperationsHub.Route + "/negotiate?negotiateVersion=1";
        using var anonymous = f.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(path, null)).StatusCode);
        using var viewer = await f.Operator(Roles.Viewer);
        Assert.Equal(HttpStatusCode.OK, (await viewer.PostAsync(path, null)).StatusCode);
        viewer.DefaultRequestHeaders.Add("Origin", "https://untrusted.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(path, null)).StatusCode);
        viewer.DefaultRequestHeaders.Remove("Origin");
        await f.Db.Users.ExecuteUpdateAsync(q => q.SetProperty(x => x.IsActive, false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await viewer.PostAsync(path, null)).StatusCode);
    }

    [Fact]
    public void AudienceIsExplicitAndRestrictsSensitiveOperations()
    {
        foreach (var type in Enum.GetValues<OperationType>())
        {
            var expected = type switch
            {
                OperationType.HealthCheckCompleted or OperationType.ServiceHealthChanged or OperationType.ServiceChanged
                    or OperationType.IncidentCreated or OperationType.IncidentStatusChanged or OperationType.IncidentResolved
                    => Audience.Dashboard,
                OperationType.SimulatorModeChanged => Audience.LocalAdmin,
                _ => Audience.Operations
            };
            Assert.Equal(expected, Subscribers.Required(type));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => Subscribers.Required((OperationType)999));
    }

    private sealed class Sink : IOperationsPublisher
    {
        public List<OperationEvent> Events { get; } = [];
        public Action? Inspect { get; set; }
        public void Publish(IReadOnlyList<OperationEvent> events)
        {
            Inspect?.Invoke();
            Events.AddRange(events);
            throw new InvalidOperationException("Simulated outage");
        }
    }

    [Fact]
    public async Task OnlyCommittedChangesPublishAndOutageDoesNotUndoSave()
    {
        var sink = new Sink();
        await using var db = new OpsPilotDbContext(new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseSqlite("Data Source=:memory:").Options, sink);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        var service = new MonitoredService { Name = "private-name", Description = "private-note" };
        db.Add(service);
        bool committed = false;
        sink.Inspect = () => committed = db.MonitoredServices.AsNoTracking().Any(x => x.Id == service.Id);
        await db.SaveChangesAsync();
        Assert.True(committed);
        await db.SaveChangesAsync();
        Assert.Single(sink.Events);
        service.Status = ServiceStatus.Down;
        await db.SaveChangesAsync();
        var change = sink.Events.Last();
        Assert.Equal(OperationType.ServiceHealthChanged, change.Type);
        Assert.Equal(service.Id, change.ServiceId);
        Assert.NotEqual(sink.Events.First().EventId, change.EventId);
        Assert.Equal(TimeSpan.Zero, change.OccurredAt.Offset);
        var json = JsonSerializer.Serialize(change, JsonSerializerOptions.Web);
        Assert.Contains("\"type\":\"ServiceHealthChanged\"", json);
        Assert.DoesNotContain("private-", json);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            db.Add(new MonitoredService { Name = "rolled back" });
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }
        db.Add(new HealthCheck { ServiceId = Guid.NewGuid() });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2, sink.Events.Count);
    }
}
