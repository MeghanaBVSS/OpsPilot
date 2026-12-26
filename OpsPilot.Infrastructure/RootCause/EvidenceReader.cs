using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.RootCause;
using OpsPilot.Application.Exceptions;
using OpsPilot.Domain.Enums;
using OpsPilot.Domain.Rules;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.RootCause;

public sealed class EvidenceReader(OpsPilotDbContext db)
{
    private static DateTime Utc(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Utc);

    // Reject oversized inputs rather than presenting a truncated history as a complete baseline.
    private static async Task<List<T>> Read<T>(IQueryable<T> query, int limit, string kind, CancellationToken token)
    {
        var rows = await query.Take(limit + 1).ToListAsync(token);
        if (rows.Count > limit)
            throw new BusinessRuleException($"Analysis exceeds the {kind} limit ({limit}).");
        return rows;
    }

    public async Task<AnalysisEvidence?> ReadAsync(Guid incidentId, AnalysisRequest request,
        DateTime cutoff, CancellationToken token)
    {
        var incident = await db.Incidents.AsNoTracking().Where(i => i.Id == incidentId)
            .Select(i => new { i.ServiceId, i.DetectedAt, i.CreatedAt }).SingleOrDefaultAsync(token);
        if (incident == null) return null;
        var detected = Utc(incident.DetectedAt);
        if (cutoff < detected || cutoff < incident.CreatedAt || detected < DateTime.MinValue.AddDays(1))
            throw new BusinessRuleException("The incident was not available at the selected cutoff.");
        var from = detected.AddMinutes(-request.BeforeMinutes);
        var historyStart = detected.AddMinutes(-5 * request.BeforeMinutes);
        var end = detected.AddMinutes(request.AfterMinutes);
        var through = end < cutoff ? end : cutoff;
        var primary = incident.ServiceId;

        var services = await Read(db.MonitoredServices.AsNoTracking().Where(s => s.CreatedAt <= cutoff)
            .OrderBy(s => s.Id).Select(s => new { s.Id, s.Name, s.Environment, s.Status, s.LastCheckedAt,
                s.LastStatusChangedAt, s.UpdatedAt }), 2000, "registered services", token);
        var registry = services.ToDictionary(s => s.Id);
        if (!registry.ContainsKey(primary)) throw new BusinessRuleException("Primary service unavailable at cutoff.");
        var edges = await Read(db.ServiceDependencies.AsNoTracking()
            .Where(e => e.CreatedAt <= cutoff && (e.UpdatedAt == null || e.UpdatedAt <= cutoff))
            .OrderBy(e => e.Id).Select(e => new EdgeFact(e.Id, e.ServiceId, e.DependsOnServiceId, Utc(e.CreatedAt))),
            5000, "edges", token);
        edges.RemoveAll(e => !registry.ContainsKey(e.ServiceId) || !registry.ContainsKey(e.DependsOnServiceId));

        // Include siblings sharing a dependency, even when neither depends directly on the other.
        var pairs = edges.Select(e => (e.ServiceId, e.DependsOnServiceId)).ToArray();
        var connected = new DependencyGraph(pairs.Concat(pairs.Select(e => (e.DependsOnServiceId, e.ServiceId))));
        var scope = connected.Explore(primary, token).Select(s => s.ServiceId).ToHashSet();

        var available = db.ApplicationLogs.AsNoTracking().Where(x =>
            x.LoggedAt >= historyStart && x.LoggedAt <= through && x.CreatedAt <= cutoff &&
            (x.UpdatedAt == null || x.UpdatedAt <= cutoff));
        var anchors = available.Where(x => x.ServiceId == primary && x.LoggedAt >= from &&
            x.CorrelationId != null && x.CorrelationId != "");
        var shared = await Read(available.Where(x => x.Level >= LogLevel.Error && x.LoggedAt >= from &&
                x.CorrelationId != null && anchors.Any(a => a.CorrelationId == x.CorrelationId))
            .Select(x => x.ServiceId).Distinct(), 64, "correlated services", token);
        scope.UnionWith(shared.Where(registry.ContainsKey));
        if (scope.Count > 64) throw new BusinessRuleException("Analysis supports up to 64 related services.");
        var ids = scope.Order().ToArray();
        var nodes = services.Where(s => scope.Contains(s.Id)).Select(s =>
        {
            var at = s.LastStatusChangedAt >= from ? s.LastStatusChangedAt : s.LastCheckedAt;
            var visible = at >= from && at <= through && !(s.UpdatedAt > cutoff) && !(s.LastStatusChangedAt > through);
            // Service rows are mutable. Do not backdate a later status or rename.
            return new ServiceFact(s.Id, s.UpdatedAt > cutoff ? "Historical service" : s.Name,
                s.UpdatedAt > cutoff ? "Unknown" : s.Environment, visible ? s.Status : null,
                visible ? Utc(at!.Value) : null);
        }).ToArray();

        var checks = await Read(db.HealthChecks.AsNoTracking().Where(h => ids.Contains(h.ServiceId) &&
                h.CreatedAt <= cutoff && (h.UpdatedAt == null || h.UpdatedAt <= cutoff) &&
                h.CheckedAt >= from && h.CheckedAt <= through)
            .OrderBy(h => h.CheckedAt).ThenBy(h => h.Id)
            .Select(h => new ProbeFact(h.Id, h.ServiceId, Utc(h.CheckedAt), h.Status, h.IsSuccessful)),
            5000, "health observations", token);

        var events = await Read(db.IncidentTimelines.AsNoTracking().Where(t => t.IncidentId == incidentId &&
                t.CreatedAt <= cutoff && (t.UpdatedAt == null || t.UpdatedAt <= cutoff) &&
                t.OccurredAt >= from && t.OccurredAt <= through)
            .OrderBy(t => t.OccurredAt).ThenBy(t => t.Id)
            .Select(t => new TimelineFact(t.Id, Utc(t.OccurredAt), t.EventType)), 200, "timeline events", token);

        // Never project message, stack, exception, raw source or correlation values into a snapshot.
        var data = await Read(available.Where(x => ids.Contains(x.ServiceId))
            .OrderBy(x => x.LoggedAt).ThenBy(x => x.Id)
            .Select(x => new
            {
                x.Id, x.ServiceId, x.Level, x.LoggedAt, x.ErrorFingerprint,
                HasCorrelationId = x.CorrelationId != null && x.CorrelationId != "",
                Anchor = x.LoggedAt >= from && x.Level >= LogLevel.Error && x.CorrelationId != null
                    ? anchors.Where(a => a.Id != x.Id && a.CorrelationId == x.CorrelationId)
                        .OrderBy(a => a.Id).Select(a => (Guid?)a.Id).FirstOrDefault() : null,
                Metadata = x.LoggedAt >= from && x.Level >= LogLevel.Error && x.MetadataJson != null &&
                    x.MetadataJson.Length <= 2048 ? x.MetadataJson : null
            }), 10000, "log observations", token);
        var names = services.Where(s => !(s.UpdatedAt > cutoff))
            .Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var logs = data.Select(x => new LogFact(x.Id, x.ServiceId, Utc(x.LoggedAt), x.Level,
            x.ErrorFingerprint, x.Anchor, UnknownComponent(x.Metadata, names), x.HasCorrelationId)).ToArray();
        return new(incidentId, primary, detected, from, through, nodes,
            edges.Where(e => scope.Contains(e.ServiceId) && scope.Contains(e.DependsOnServiceId)).ToArray(),
            checks.ToArray(), events.ToArray(), logs);
    }

    private static bool UnknownComponent(string? metadata, HashSet<string> names)
    {
        if (metadata == null) return false;
        try
        {
            using var json = JsonDocument.Parse(metadata);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var field in json.RootElement.EnumerateObject())
                if (field.Name is "component" or "dependencyServiceName" or "upstreamService" &&
                    field.Value.ValueKind == JsonValueKind.String &&
                    field.Value.GetString()?.Trim() is { Length: > 0 } name && !names.Contains(name))
                    return true;
        }
        catch (JsonException) { /* Ignore malformed legacy metadata. */ }
        return false;
    }
}
