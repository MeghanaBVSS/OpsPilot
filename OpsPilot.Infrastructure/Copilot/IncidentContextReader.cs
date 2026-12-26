using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;
using OpsPilot.Domain.Enums;
using OpsPilot.Domain.Rules;
using OpsPilot.Infrastructure.Persistence;
using static OpsPilot.Application.DTOs.Copilot.EvidenceKind;
using static OpsPilot.Application.DTOs.Copilot.ClaimType;
using static OpsPilot.Application.Services.Copilot.QuestionPolicy;

namespace OpsPilot.Infrastructure.Copilot;

public sealed class IncidentContextReader(OpsPilotDbContext db, IRootCauseManager analyses,
    IAnomalyManager anomalies, TimeProvider clock)
{
    private static DateTime Utc(DateTime at) => DateTime.SpecifyKind(at, DateTimeKind.Utc);

    // Only server-authored phrases, enums and measurements are model visible.
    private static (EvidenceKind Kind, string Detail) Event(string type) => type switch
    {
        "INCIDENT_CREATED" => (Timeline, "Incident opened."),
        "ALERT_GENERATED" => (Timeline, "Alert generated."),
        "INCIDENT_ACKNOWLEDGED" => (Timeline, "Incident acknowledged."),
        "INCIDENT_ASSIGNED" => (Timeline, "Assignment changed."),
        "STATUS_CHANGED" => (Timeline, "Status changed."),
        "SERVICE_RECOVERED" => (Recovery, "Monitoring observed recovery."),
        "INCIDENT_RESOLVED" or "INCIDENT_MANUALLY_RESOLVED" => (Recovery, "Incident marked resolved."),
        "MITIGATION_APPLIED" => (Mitigation, "Mitigation recorded. Review the original event for details."),
        _ => (Timeline, "Timeline event recorded.")
    };

    public async Task<CopilotContext?> IncidentAsync(Guid id, CancellationToken token)
    {
        var incident = await db.Incidents.AsNoTracking().Where(i => i.Id == id)
            .Select(i => new { i.ServiceId, i.Service.Name, i.Severity, i.Status, i.DetectedAt,
                i.ResolvedAt, i.Service.ServiceType }).SingleOrDefaultAsync(token);
        if (incident == null) return null;
        var rows = new List<EvidenceRef>();
        var names = new Dictionary<Guid,string?> { [incident.ServiceId] = Label(incident.Name) };
        void Add(EvidenceKind kind, ClaimType classification, string source, DateTime at, string detail, Guid? service = null)
        {
            var sid = service ?? incident.ServiceId;
            rows.Add(new($"E{rows.Count+1}", id, kind, classification, source, Utc(at), sid, names.GetValueOrDefault(sid), detail));
        }

        var at = Utc(incident.DetectedAt);
        Add(Incident, Observed, id.ToString(), at,
            $"{incident.Severity} incident on a {incident.ServiceType} service. Current status is {incident.Status}.");
        var snapshot = await analyses.LatestAsync(id, token);
        var services = new HashSet<Guid> { incident.ServiceId };
        if (snapshot != null && snapshot.IncidentId == id && snapshot.Evidence.IncidentId == id)
        {
            var leading = snapshot.Findings.Candidates[0];
            var sid = leading.Service.Id;
            services.Add(sid);
            names[sid] = Label(leading.Service.Name);
            var key = snapshot.AnalysisId.ToString();
            var supported = !snapshot.Findings.Inconclusive && snapshot.Findings.SuspectedServiceId == sid;
            Add(EvidenceKind.RootCause, supported ? Suspected : Unknown, key, snapshot.AnalyzedAt,
                supported ? FormattableString.Invariant($"RCA ranked this service first with {leading.Score.Total}/100 evidence points and {leading.Score.CoveragePercent}% coverage. Attribution is unverified.")
                    : "RCA was inconclusive. No unique supported cause.", sid);
            if (leading.Contradictions.Length > 0)
                Add(CounterEvidence, Observed, key, snapshot.AnalyzedAt,
                    $"RCA recorded {leading.Contradictions.Length} counter-signals. Review the snapshot before attribution.", sid);
            if (leading.FirstFailure is { } first)
                Add(Health, Observed, first.HealthCheckId?.ToString() ?? sid.ToString(), first.At,
                    $"First recorded symptom in the analysis window was {first.Status}.", sid);
            if (leading.Anomaly.Observed is long volume && leading.Anomaly.Expected is double expected)
                Add(Anomaly, Inferred, key, snapshot.Evidence.DetectedAt, FormattableString.Invariant(
                    $"Pre-detection errors {volume}, expected {expected:F2}. Spike flag {leading.Anomaly.IsAnomaly}."), sid);
        }
        if (incident.ResolvedAt is DateTime resolved)
            Add(Recovery, Observed, id.ToString(), resolved, "Resolution recorded in the incident lifecycle.");

        var graph = await db.ServiceDependencies.AsNoTracking().OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.ServiceId, e.DependsOnServiceId, e.CreatedAt })
            .Take(5001).ToListAsync(token);
        bool truncated = graph.Count > 5000;
        if (!truncated)
        {
            var topology = new DependencyGraph(graph.Select(e => (e.ServiceId, e.DependsOnServiceId)));
            var impact = topology.FindDependents(incident.ServiceId, token).ToArray();
            var direct = impact.Count(i => i.Depth == 1);
            Add(BlastRadius, Inferred, incident.ServiceId.ToString(), clock.GetUtcNow().UtcDateTime,
                $"Current topology exposes {direct} direct and {impact.Length - direct} indirect dependents. Actual impact is unknown.");
            var dependencies = graph.Where(e => e.ServiceId == incident.ServiceId).Take(5).ToArray();
            var providers = dependencies.Select(e => e.DependsOnServiceId).ToArray();
            if (providers.Length > 0)
            {
                var labels = await db.MonitoredServices.Where(s => providers.Contains(s.Id))
                    .Select(s => new { s.Id, s.Name, s.ServiceType }).ToDictionaryAsync(s => s.Id, token);
                foreach (var edge in dependencies)
                {
                    if (!labels.TryGetValue(edge.DependsOnServiceId, out var provider)) continue;
                    names[provider.Id] = Label(provider.Name);
                    services.Add(provider.Id);
                    Add(Dependency, Observed, edge.Id.ToString(), edge.CreatedAt,
                        $"The incident service has a recorded dependency on this {provider.ServiceType} service.", provider.Id);
                }
            }
        }

        var from = at.AddMinutes(-15);
        var to = incident.ResolvedAt is DateTime closed ? Utc(closed) : clock.GetUtcNow().UtcDateTime;
        if (to > at.AddDays(1)) { to = at.AddDays(1); truncated = true; }
        var ids = services.ToArray();
        var probes = await db.HealthChecks.Where(h => ids.Contains(h.ServiceId) && h.CheckedAt >= from && h.CheckedAt <= to)
            .OrderByDescending(h => h.CheckedAt).ThenBy(h => h.Id)
            .Select(h => new { h.Id, h.ServiceId, h.CheckedAt, h.Status, h.IsSuccessful }).Take(9).ToListAsync(token);
        truncated |= probes.Count > 8;
        foreach (var p in probes.Take(8))
            Add(Health, Observed, p.Id.ToString(), p.CheckedAt, $"Probe status {p.Status}, successful {p.IsSuccessful}.", p.ServiceId);

        var logs = await db.ApplicationLogs.AsNoTracking().Where(l => ids.Contains(l.ServiceId) &&
                l.LoggedAt >= from && l.LoggedAt <= to && l.Level >= LogLevel.Error)
            .OrderByDescending(l => l.Level).ThenByDescending(l => l.LoggedAt).ThenBy(l => l.Id)
            .Select(l => new { l.Id, l.ServiceId, l.LoggedAt, l.Level, l.ErrorFingerprint,
                Timeout = l.Message.ToLower().Contains("timeout") || l.Message.ToLower().Contains("timed out") })
            .Take(51).ToListAsync(token);
        truncated |= logs.Count > 50;
        foreach (var group in logs.Take(50).Where(l => l.ErrorFingerprint != null)
                     .GroupBy(l => new { l.ServiceId, l.ErrorFingerprint }).OrderByDescending(g => g.Count()).Take(4))
        {
            var fingerprint = group.Key.ErrorFingerprint!;
            if (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigit)) continue;
            Add(Pattern, Observed, fingerprint, group.Max(l => l.LoggedAt),
                $"One fingerprint occurs {group.Count()} times in the selected error sample.", group.Key.ServiceId);
        }
        foreach (var log in logs.Take(6))
            Add(ErrorLog, Observed, log.Id.ToString(), log.LoggedAt,
                log.Timeout ? $"{log.Level} event mentions a timeout." : $"{log.Level} event recorded.", log.ServiceId);
        if (!rows.Any(r => r.Kind == Anomaly))
        {
            var result = await anomalies.AnalyzeAsync(new() { ServiceId = incident.ServiceId, ToDate = at, IncludeNormal = true }, token);
            if (result.Items.FirstOrDefault()?.Assessment is { Expected: double average, Observed: long observed } assessment)
                Add(Anomaly, Inferred, incident.ServiceId.ToString(), at, FormattableString.Invariant(
                    $"Pre-detection errors {observed}, expected {average:F2}. Spike flag {assessment.IsAnomaly}."));
        }

        var events = await db.IncidentTimelines.Where(t => t.IncidentId == id)
            .OrderByDescending(t => t.OccurredAt).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.EventType, t.OccurredAt }).Take(13).ToListAsync(token);
        truncated |= events.Count > 12;
        foreach (var entry in events.Take(12))
        {
            var (kind, detail) = Event(entry.EventType);
            Add(kind, Observed, entry.Id.ToString(), entry.OccurredAt, detail);
        }
        return new(rows.ToArray(), Truncated: truncated);
    }

    public async Task<CopilotContext> HandoverAsync(CancellationToken token)
    {
        var active = await db.Incidents.AsNoTracking()
            .Where(i => i.Status != IncidentStatus.Resolved && i.Status != IncidentStatus.Closed)
            .OrderBy(i => i.Severity).ThenByDescending(i => i.DetectedAt).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id, i.ServiceId, i.Service.Name, i.Severity, i.AssignedTeam, i.Status, i.DetectedAt,
                Recent = i.Timeline.OrderByDescending(t => t.OccurredAt).ThenBy(t => t.Id)
                    .Select(t => new { t.Id, t.EventType, t.OccurredAt }).FirstOrDefault(),
                Latest = db.RootCauseAnalyses.Where(a => a.IncidentId == i.Id && a.AnalysisKey != null)
                    .OrderByDescending(a => a.AnalyzedAt).ThenBy(a => a.Id)
                    .Select(a => new { a.Id, a.AnalyzedAt, a.SuspectedServiceId }).FirstOrDefault()
            }).Take(11).ToListAsync(token);

        var rows = new List<EvidenceRef>();
        var shift = new List<ShiftIncident>();
        foreach (var incident in active.Take(10))
        {
            void Add(EvidenceKind kind, Guid id, DateTime time, string detail)
                => rows.Add(new($"E{rows.Count+1}", incident.Id, kind, Observed, id.ToString(),
                    Utc(time), incident.ServiceId, Label(incident.Name), detail));
            Add(Incident, incident.Id, incident.DetectedAt, $"{incident.Severity} incident is {incident.Status}.");
            if (incident.Recent is { } change)
                Add(Change, change.Id, change.OccurredAt, Event(change.EventType).Detail);
            if (incident.Latest is { } analysis)
                Add(EvidenceKind.RootCause, analysis.Id, analysis.AnalyzedAt, analysis.SuspectedServiceId == null
                    ? "Latest analysis was inconclusive." : "Latest analysis recorded an unverified suspect.");
            shift.Add(new(incident.Id, incident.Severity, incident.Status, Label(incident.AssignedTeam),
                rows.Where(r => r.IncidentId == incident.Id).Select(r => r.Key).ToArray(),
                "Resolution remains outstanding.", incident.Latest == null
                    ? "Review service health and collect incident evidence." : "Review the latest RCA and counter-signals."));
        }
        return new(rows.OrderByDescending(r => r.Kind == Incident).ToArray(), shift.ToArray(), active.Count > 10);
    }
}

