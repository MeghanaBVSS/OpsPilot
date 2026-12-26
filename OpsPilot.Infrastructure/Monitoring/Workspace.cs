using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Security;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Monitoring;

public sealed class Workspace(OpsPilotDbContext db, TimeProvider clock, ICurrentOperator current) : IWorkspace
{
    public async Task<List<ProbeSummary>> ChecksAsync(Guid? serviceId, CancellationToken token)
    {
        var checks = db.HealthChecks.AsNoTracking();
        if (serviceId.HasValue)
            checks = checks.Where(h => h.ServiceId == serviceId).OrderByDescending(h => h.CheckedAt)
                .ThenByDescending(h => h.Id).Take(120);
        else
            checks = checks.Where(h => h.Id == db.HealthChecks.Where(x => x.ServiceId == h.ServiceId)
                .OrderByDescending(x => x.CheckedAt).ThenByDescending(x => x.Id).Select(x => x.Id).First());
        return await checks.Select(h => new ProbeSummary(h.ServiceId, h.CheckedAt, h.ResponseTimeMs,
            h.Status, h.HttpStatusCode)).ToListAsync(token);
    }

    public async Task<ActivitySeries> ActivityAsync(int hours, Guid? serviceId, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var minutes = hours switch { <= 1 => 2, <= 6 => 10, <= 24 => 30, _ => 240 };
        var from = now.AddHours(-hours);
        from = from.Date.AddMinutes(Math.Floor(from.TimeOfDay.TotalMinutes / minutes) * minutes);
        var health = db.HealthChecks.Where(x => x.CheckedAt >= from && x.CheckedAt <= now);
        var incidents = db.Incidents.Where(x => x.DetectedAt >= from && x.DetectedAt <= now);
        var logs = db.ApplicationLogs.Where(x => x.LoggedAt >= from && x.LoggedAt <= now &&
            x.Level >= Domain.Enums.LogLevel.Error);
        if (serviceId.HasValue)
        {
            health = health.Where(x => x.ServiceId == serviceId);
            incidents = incidents.Where(x => x.ServiceId == serviceId);
            logs = logs.Where(x => x.ServiceId == serviceId);
        }
        // Aggregate in the database before filling empty time buckets. Never infer a zero latency.
        var latency = await health.GroupBy(x => new { Day = x.CheckedAt.Date,
            Slot = (x.CheckedAt.Hour * 60 + x.CheckedAt.Minute) / minutes })
            .Select(g => new { g.Key.Day, g.Key.Slot, Average = g.Average(x => (double)x.ResponseTimeMs) })
            .ToDictionaryAsync(x => x.Day.AddMinutes(x.Slot * minutes), x => (double?)x.Average, token);
        var counts = await incidents.GroupBy(x => new { Day = x.DetectedAt.Date,
            Slot = (x.DetectedAt.Hour * 60 + x.DetectedAt.Minute) / minutes, x.Severity })
            .Select(g => new { g.Key.Day, g.Key.Slot, g.Key.Severity, Count = g.Count() }).ToListAsync(token);
        var byTime = counts.GroupBy(x => x.Day.AddMinutes(x.Slot * minutes)).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        var errors = await logs.GroupBy(x => new { Day = x.LoggedAt.Date,
            Slot = (x.LoggedAt.Hour * 60 + x.LoggedAt.Minute) / minutes })
            .Select(g => new { g.Key.Day, g.Key.Slot, Count = g.Count() })
            .ToDictionaryAsync(x => x.Day.AddMinutes(x.Slot * minutes), x => x.Count, token);
        var points = new List<IntervalMetrics>();
        for (var at = from; at <= now; at = at.AddMinutes(minutes))
            points.Add(new(at, latency.GetValueOrDefault(at), byTime.GetValueOrDefault(at), errors.GetValueOrDefault(at)));
        return new(minutes, points.ToArray(), counts.GroupBy(x => x.Severity).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)));
    }

    public Task<List<ConversationDto>> ConversationsAsync(Guid incidentId, int offset, int size, CancellationToken token)
        => db.CopilotConversations.AsNoTracking().Where(x => x.IncidentId == incidentId && x.OwnerUserId == current.Id)
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip(offset).Take(size)
            .Select(x => new ConversationDto(x.Id, x.IncidentId, x.CreatedAt, x.TurnCount)).ToListAsync(token);
}
