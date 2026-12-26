using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.RootCause;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.RootCause;

namespace OpsPilot.Tests.RootCause;

public class ScheduleTests
{
    private sealed class TestClock(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task WorkerIsolatesErrorsAndHonorsCooldownAndNewEvidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var clock = new TestClock(DateTime.UtcNow);
        var settings = new RootCauseOptions { BatchSize = 2, CooldownMinutes = 10 };
        var registrations = new ServiceCollection();
        registrations.AddDbContext<OpsPilotDbContext>(o => o.UseSqlite(connection));
        registrations.AddSingleton(settings);
        registrations.AddSingleton<TimeProvider>(clock);
        registrations.AddScoped<EvidenceReader>();
        registrations.AddScoped<RootCauseSchedule>();
        registrations.AddSingleton<RootCauseEngine>();
        registrations.AddScoped<IRootCauseManager, RootCauseManager>();
        await using var provider = registrations.BuildServiceProvider(validateScopes: true);
        var worker = new RootCauseWorker(provider.GetRequiredService<IServiceScopeFactory>(), settings, clock,
            NullLogger<RootCauseWorker>.Instance);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
        await db.Database.EnsureCreatedAsync();
        var start = clock.Now;
        var missing = new MonitoredService { Name = "Unavailable at cutoff", CreatedAt = start.AddDays(1) };
        var service = new MonitoredService { Name = "Second", CreatedAt = start.AddDays(-1) };
        var incident = new Incident
        {
            IncidentNumber = "Good", ServiceId = service.Id, CreatedAt = start, DetectedAt = start
        };
        db.AddRange(service, missing, incident, new Incident
        {
            IncidentNumber = "Skipped", ServiceId = missing.Id, CreatedAt = start.AddMinutes(-1), DetectedAt = start.AddMinutes(-1)
        });
        await db.SaveChangesAsync();

        await worker.ProcessBatchAsync(default);
        Assert.Equal(incident.Id, (await db.RootCauseAnalyses.SingleAsync()).IncidentId);
        clock.Now = start.AddMinutes(1);
        db.Add(new IncidentTimeline { IncidentId = incident.Id, EventType = "ALERT_GENERATED",
            OccurredAt = clock.Now, CreatedAt = clock.Now });
        await db.SaveChangesAsync();
        await worker.ProcessBatchAsync(default);
        Assert.Equal(1, await db.RootCauseAnalyses.CountAsync());
        clock.Now = start.AddMinutes(11);
        await worker.ProcessBatchAsync(default);
        Assert.Equal(2, await db.RootCauseAnalyses.CountAsync());

        clock.Now = start.AddMinutes(22);
        db.Add(new HealthCheck { ServiceId = service.Id, CheckedAt = start.AddMinutes(2), CreatedAt = clock.Now });
        await db.SaveChangesAsync();
        await worker.ProcessBatchAsync(default);
        Assert.Equal(2, await db.RootCauseAnalyses.CountAsync());
        db.Add(new ApplicationLog { ServiceId = service.Id, Level = LogLevel.Error, Message = "Synthetic",
            LoggedAt = start.AddMinutes(2), CreatedAt = clock.Now });
        await db.SaveChangesAsync();
        await worker.ProcessBatchAsync(default);
        Assert.Equal(3, await db.RootCauseAnalyses.CountAsync());
        await worker.ProcessBatchAsync(default);
        Assert.Equal(3, await db.RootCauseAnalyses.CountAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.ProcessBatchAsync(new CancellationToken(true)));
    }

    [Fact]
    public void InvalidSchedulerLimitsFailValidation()
    {
        Assert.Throws<ArgumentException>(() => new RootCauseOptions { PollSeconds = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new RootCauseOptions { BatchSize = 26 }.Validate());
        Assert.Throws<ArgumentException>(() => new RootCauseOptions { CooldownMinutes = 0 }.Validate());
    }
}
