using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Intelligence;

public sealed class IncidentCorrelation(OpsPilotDbContext db) : IIncidentCorrelation
{
    public async Task<IncidentEvidenceDto?> GetAsync(Guid incidentId, CorrelationQuery query, CancellationToken token)
    {
        var incident = await db.Incidents.AsNoTracking().Where(i => i.Id == incidentId)
            .Select(i => new { i.ServiceId, i.Service.Name, i.Service.Environment, i.DetectedAt })
            .SingleOrDefaultAsync(token);
        if (incident == null) return null;
        var root = new EvidenceService(incident.ServiceId, incident.Name, incident.Environment);
        var detected = DateTime.SpecifyKind(incident.DetectedAt, DateTimeKind.Utc);
        var from = detected.AddMinutes(-query.BeforeMinutes);
        var to = detected.AddMinutes(query.AfterMinutes);
        var edges = await db.ServiceDependencies.AsNoTracking()
            .Select(e => new { e.ServiceId, e.DependsOnServiceId }).ToListAsync(token);
        var links = CorrelationScorer.Relations(root.Id,
            edges.Select(e => (e.ServiceId, e.DependsOnServiceId)).ToList(), token);
        var relatedIds = links.Keys.ToArray();
        var window = db.ApplicationLogs.AsNoTracking().Where(x => x.LoggedAt >= from && x.LoggedAt < to);
        // Anchor IDs can come from routine requests too. Never count a log as matching itself.
        var anchors = window.Where(a => a.ServiceId == root.Id && a.CorrelationId != null && a.CorrelationId != "");
        const int limit = 10000;
        var rows = await window.Where(x => x.Level >= LogLevel.Error && x.ErrorFingerprint != null)
            .Select(x => new
            {
                x.Id, x.ServiceId, x.Service.Name, x.Service.Environment, x.ErrorFingerprint, x.Level, x.LoggedAt,
                Shared = x.CorrelationId != null && anchors.Any(a => a.Id != x.Id && a.CorrelationId == x.CorrelationId)
            })
            .Where(x => relatedIds.Contains(x.ServiceId) || x.Shared)
            .Take(limit + 1).ToListAsync(token);
        if (rows.Count > limit)
            throw new BusinessRuleException("More than 10,000 candidate errors. Narrow the incident window.");

        var events = rows.Select(x => new EvidenceLog(x.Id, x.ErrorFingerprint!,
            new(x.ServiceId, x.Name, x.Environment), x.LoggedAt, x.Level, x.Shared)).ToList();
        return CorrelationScorer.Rank(incidentId, root, detected, from, to, query, links, events, token);
    }
}
