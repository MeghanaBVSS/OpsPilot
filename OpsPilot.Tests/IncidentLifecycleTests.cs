using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests;

[Collection("Local SQL Server")]
public sealed class IncidentLifecycleTests
{
    [SqlServerFact, Trait("Category", "SqlServer")]
    public async Task ManualResolutionPersistsNotesAndResolvesAlert()
    {
        await WithIncident(IncidentStatus.Investigating, async (db, client, id, _) =>
        {
            const string notes = "Verified recovery of synthetic checkout.";
            using var result = await client.PatchAsJsonAsync($"/api/incidents/{id}/resolve", new { resolutionNotes = notes });
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var incident = await db.Incidents.SingleAsync(i => i.Id == id);
            Assert.Equal(IncidentStatus.Resolved, incident.Status);
            Assert.Equal(notes, incident.ResolutionNotes);
            Assert.NotNull(incident.ResolvedAt);
            var alert = await db.Alerts.SingleAsync(a => a.IncidentId == id);
            Assert.Equal(AlertStatus.Resolved, alert.Status);
            Assert.Equal(incident.ResolvedAt, alert.ResolvedAt);
            var entry = await db.IncidentTimelines.SingleAsync(t => t.IncidentId == id);
            Assert.Equal("INCIDENT_MANUALLY_RESOLVED", entry.EventType);
            Assert.False(entry.IsSystemGenerated);
        });
    }

    [SqlServerFact, Trait("Category", "SqlServer")]
    public async Task ConcurrentCloseReturnsConflictAndWritesOneTimelineEntry()
    {
        await WithIncident(IncidentStatus.Resolved, async (db, client, id, gate) =>
        {
            var path = $"/api/incidents/{id}/status";
            var stale = client.PatchAsJsonAsync(path, new { status = "Closed", notes = "Stale writer" });
            try
            {
                await gate.Loaded.Task.WaitAsync(TimeSpan.FromSeconds(20));
                using var winner = await client.PatchAsJsonAsync(path, new { status = "Closed", notes = "Winner" });
                Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
            }
            finally { gate.Resume.TrySetResult(); }
            using var loser = await stale;
            Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
            var incident = await db.Incidents.SingleAsync(i => i.Id == id);
            Assert.Equal(IncidentStatus.Closed, incident.Status);
            Assert.NotNull(incident.ClosedAt);
            var entry = await db.IncidentTimelines.SingleAsync(t => t.IncidentId == id);
            Assert.Contains("Winner", entry.Description);
        });
    }

    // Pause after validation but before SQL. Two request scopes read Resolved,
    // while commands on the shared rollback-only test connection stay sequential.
    private sealed class CloseGate : SaveChangesInterceptor
    {
        public TaskCompletionSource Loaded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        {
            if (data.Context!.ChangeTracker.Entries<Incident>().Any(e =>
                e.State == EntityState.Modified && e.Entity.Status == IncidentStatus.Closed) && Loaded.TrySetResult())
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(40), token);
            return result;
        }
    }

    private static async Task WithIncident(IncidentStatus status,
        Func<OpsPilotDbContext, HttpClient, Guid, CloseGate, Task> verify)
    {
        await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER"));
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        var gate = new CloseGate();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlServer(connection)
            .AddInterceptors(gate).Options;
        await using var db = new OpsPilotDbContext(options);
        await db.Database.UseTransactionAsync(tx);
        var service = new MonitoredService { Name = $"Synthetic-{Guid.NewGuid():N}", ServiceType = ServiceType.RestApi };
        var incident = new Incident { Service = service, Title = "Synthetic incident", Status = status,
            IncidentNumber = $"INC-20261226-{Guid.NewGuid():N}",
            ResolvedAt = status == IncidentStatus.Resolved ? DateTime.UtcNow : null };
        db.Alerts.Add(new Alert { Service = service, Incident = incident, Fingerprint = Guid.NewGuid().ToString("N"),
            Status = status == IncidentStatus.Resolved ? AlertStatus.Resolved : AlertStatus.Active,
            Title = "Synthetic alert", Message = "Checkout failed" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await using var app = ApiTestHost.Host(options, tx);
        using var client = ApiTestHost.Client(app);
        try { await verify(db, client, incident.Id, gate); }
        finally { await tx.RollbackAsync(); }
    }
}
