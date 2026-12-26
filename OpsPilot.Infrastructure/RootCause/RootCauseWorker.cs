using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.RootCause;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.RootCause;

// Existing incident, timeline and ingestion records are the durable triggers. No work
// runs in the monitoring or incident transaction, and a routine probe alone never schedules RCA.
public sealed class RootCauseSchedule(OpsPilotDbContext db, RootCauseOptions options, TimeProvider clock)
{
    public Task<List<Guid>> DueAsync(Guid[] deferred, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-1);
        var cooldown = now.AddMinutes(-options.CooldownMinutes);
        var snapshots = db.RootCauseAnalyses.Where(a => a.AnalysisKey != null);
        var recent = db.Incidents.Where(i => i.CreatedAt >= since && i.CreatedAt <= now && i.DetectedAt <= now);
        if (deferred.Length > 0) recent = recent.Where(i => !deferred.Contains(i.Id));
        return recent.Where(i => !snapshots.Any(a => a.IncidentId == i.Id && a.AnalyzedAt > cooldown))
            .Where(i => !snapshots.Any(a => a.IncidentId == i.Id && a.EvidenceCutoff >= i.CreatedAt &&
                !db.IncidentTimelines.Any(t => t.IncidentId == i.Id &&
                    t.OccurredAt >= i.DetectedAt.AddMinutes(-15) && t.OccurredAt <= i.DetectedAt.AddMinutes(5) &&
                    t.CreatedAt <= now && t.OccurredAt <= now &&
                    (t.CreatedAt > a.EvidenceCutoff || t.OccurredAt > a.EvidenceCutoff)) &&
                !db.ApplicationLogs.Any(l => l.ServiceId == i.ServiceId &&
                    l.Level >= Domain.Enums.LogLevel.Error &&
                    l.LoggedAt >= i.DetectedAt.AddMinutes(-15) && l.LoggedAt <= i.DetectedAt.AddMinutes(5) &&
                    l.CreatedAt <= now && l.LoggedAt <= now &&
                    (l.CreatedAt > a.EvidenceCutoff || l.LoggedAt > a.EvidenceCutoff))))
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id).Select(i => i.Id)
            .Take(options.BatchSize).ToListAsync(token);
    }
}

public sealed class RootCauseWorker(IServiceScopeFactory scopes, RootCauseOptions options,
    TimeProvider clock, ILogger<RootCauseWorker> logger) : BackgroundService
{
    private readonly Dictionary<Guid, DateTime> _deferred = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Automatic) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.PollSeconds), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning("Root cause polling failed ({Type}). Retrying next interval.", error.GetType().Name);
            }
        }
    }

    public async Task ProcessBatchAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var id in _deferred.Where(x => x.Value <= now).Select(x => x.Key).ToArray())
            _deferred.Remove(id);

        await using var batch = scopes.CreateAsyncScope();
        var schedule = batch.ServiceProvider.GetRequiredService<RootCauseSchedule>();
        var due = await schedule.DueAsync(_deferred.Keys.ToArray(), token);
        foreach (var id in due)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var manager = scope.ServiceProvider.GetRequiredService<IRootCauseManager>();
                await manager.AnalyzeAsync(id, new(), token);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                if (_deferred.Count < 256) _deferred[id] = now.AddMinutes(options.CooldownMinutes);
                logger.LogWarning("Root cause analysis failed for {IncidentId} ({Type}).", id, error.GetType().Name);
            }
        }
    }
}
