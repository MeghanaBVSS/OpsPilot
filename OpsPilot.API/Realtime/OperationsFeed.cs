using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Realtime;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.API.Realtime;

public sealed class OperationsQueue(ILogger<OperationsQueue> logger) : IOperationsPublisher
{
    private readonly Channel<OperationEvent> events = Channel.CreateBounded<OperationEvent>(
        new BoundedChannelOptions(4096) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest },
        _ => logger.LogWarning("Operations feed full. Oldest invalidation dropped."));
    public void Publish(IReadOnlyList<OperationEvent> batch)
    {
        foreach (var item in batch) events.Writer.TryWrite(item);
    }
    internal List<OperationEvent> Drain()
    {
        var batch = new List<OperationEvent>();
        while (batch.Count < 512 && events.Reader.TryRead(out var item)) batch.Add(item);
        return batch;
    }
}

public sealed class OperationsFeed(OperationsQueue queue, Subscribers subscribers, IServiceScopeFactory scopes,
    IHubContext<OperationsHub, IOperationsClient> hub, TimeProvider clock, ILogger<OperationsFeed> logger)
    : BackgroundService
{
    private DateTimeOffset nextCheck;
    private readonly HashSet<Guid> anomalies = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(300));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var batch = queue.Drain();
            if (subscribers.Active.IsEmpty || (batch.Count == 0 && clock.GetUtcNow() < nextCheck)) continue;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                var token = timeout.Token;
                if (batch.Any(e => e.Type == OperationType.ErrorActivity))
                {
                    try { await DetectAsync(scope.ServiceProvider.GetRequiredService<IAnomalyManager>(), batch, token); }
                    catch (Exception) { logger.LogWarning("Live anomaly assessment unavailable."); }
                }
                var db = scope.ServiceProvider.GetRequiredService<OpsPilotDbContext>();
                var recipients = await ValidateAsync(db, token);
                nextCheck = clock.GetUtcNow().AddSeconds(10);
                foreach (var group in recipients.GroupBy(c => c.Audience))
                {
                    var allowed = batch.Where(e => Subscribers.Required(e.Type) <= group.Key).ToArray();
                    if (allowed.Length == 0) continue;
                    await hub.Clients.Clients(group.Select(c => c.ConnectionId).ToArray())
                        .Operations(allowed).WaitAsync(token);
                }
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Operations delivery skipped. Clients can recover through authenticated reads.");
            }
        }
    }

    // A single query for the batch. Check a snapshot so a concurrent connection cannot escape validation.
    internal async Task<List<Subscriber>> ValidateAsync(OpsPilotDbContext db, CancellationToken token)
    {
        var clients = subscribers.Active.Values.ToArray();
        var ids = clients.Select(c => c.SessionId).Distinct().ToArray();
        var now = clock.GetUtcNow();
        var sessions = await db.UserSessions.AsNoTracking().Where(s => ids.Contains(s.Id) &&
            s.RevokedAt == null && s.ExpiresAt > now.UtcDateTime && s.User.IsActive &&
            s.User.SecurityStamp == s.SecurityStamp)
            .Select(s => new { s.Id, s.UserId, s.User.LockoutEnabled, s.User.LockoutEnd }).ToListAsync(token);
        var active = sessions.Where(s => !s.LockoutEnabled || s.LockoutEnd == null || s.LockoutEnd <= now)
            .Select(s => (s.Id, s.UserId)).ToHashSet();
        var valid = new List<Subscriber>();
        foreach (var c in clients)
        {
            if (c.Expires > clock.GetUtcNow() && active.Contains((c.SessionId, c.UserId))) valid.Add(c);
            else if (subscribers.Active.TryRemove(c.ConnectionId, out _)) c.Disconnect();
        }
        return valid;
    }

    private async Task DetectAsync(IAnomalyManager detector, List<OperationEvent> batch, CancellationToken token)
    {
        var affected = batch.Where(e => e.Type == OperationType.ErrorActivity).Select(e => e.ServiceId).ToHashSet();
        var active = new HashSet<Guid>();
        var cutoff = clock.GetUtcNow();
        for (var page = 1; ; page++)
        {
            var result = await detector.AnalyzeAsync(new() { ToDate = cutoff, PageSize = 100, PageNumber = page }, token);
            foreach (var item in result.Items)
            {
                active.Add(item.ServiceId);
                if (affected.Contains(item.ServiceId) && !anomalies.Contains(item.ServiceId))
                    batch.Add(new(OperationType.AnomalyDetected, item.ServiceId, Count: item.Assessment.Observed));
            }
            if (!result.HasNextPage) break;
        }
        anomalies.Clear();
        anomalies.UnionWith(active);
    }
}
