using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.DTOs.RootCause;
using OpsPilot.Domain.Enums;
using OpsPilot.Domain.Rules;

namespace OpsPilot.Application.Services.RootCause;

public sealed class RootCauseEngine(RootCauseOptions options)
{
    public const string Method = "WeightedEvidence";
    public const string Version = "1.0";

    public AnalysisFindings Analyze(AnalysisEvidence evidence, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var services = evidence.Services.ToDictionary(s => s.Id);
        var root = services[evidence.PrimaryId];
        var edges = evidence.Edges.Where(e => services.ContainsKey(e.ServiceId) && services.ContainsKey(e.DependsOnServiceId))
            .OrderBy(e => e.ServiceId).ThenBy(e => e.DependsOnServiceId)
            .Select(e => (e.ServiceId, e.DependsOnServiceId)).ToArray();
        var graph = new DependencyGraph(edges);
        var relations = CorrelationScorer.Relations(root.Id, edges, token);
        var upstream = graph.Explore(root.Id, token).Select(x => x.ServiceId).ToHashSet();
        var failures = Failures(evidence).Where(f => services.ContainsKey(f.ServiceId))
            .OrderBy(f => f.At).ThenBy(f => f.ServiceId).ThenBy(f => f.HealthCheckId)
            .DistinctBy(f => f.ServiceId).ToArray();
        var first = failures.ToDictionary(x => x.ServiceId);
        var primaryFailure = first.GetValueOrDefault(root.Id)?.At ?? evidence.DetectedAt;
        var logs = evidence.Logs.ToLookup(l => l.ServiceId);
        var probes = evidence.Checks.ToLookup(h => h.ServiceId);
        var correlated = Correlate(evidence, services, relations, token).ToLookup(l => l.Observed.Service.Id);
        var candidates = new List<CauseCandidate>();

        foreach (var service in evidence.Services)
        {
            token.ThrowIfCancellationRequested();
            var id = service.Id;
            var failure = first.GetValueOrDefault(id);
            var reference = id == root.Id ? evidence.DetectedAt : primaryFailure;
            var errors = logs[id].Where(l => l.At >= evidence.From && l.Level >= LogLevel.Error).ToArray();
            var impact = graph.FindDependents(id, token).Select(visit =>
            {
                var observed = first.GetValueOrDefault(visit.ServiceId);
                return new PotentialImpact(visit.ServiceId, visit.Depth, visit.PathToRoot().ToArray(),
                    observed != null, failure != null && observed != null && failure.At < observed.At);
            }).ToArray();
            var common = impact.Count(x => x.ObservedFailure) >= 2;
            var hasRelation = relations.TryGetValue(id, out var link);
            var anchored = errors.Any(x => x.AnchorLogId != null);
            // A disconnected service needs observed request evidence. A sibling can be an
            // affected service without being a cause of the primary incident.
            if (id != root.Id && !anchored && (!hasRelation || (failure == null && errors.Length == 0 && !common)))
                continue;

            var checks = probes[id].ToArray();
            var (anomaly, baseline) = Assess(evidence, logs[id]);
            var severity = errors.Length == 0 ? (decimal?)null :
                errors.Any(l => l.Level == LogLevel.Critical) ? 1m : .75m;
            decimal? topology = evidence.Edges.Length == 0 || !hasRelation ? null :
                id == root.Id || !upstream.Contains(id) ? 0m :
                common ? 1m : impact.Any(x => x.ServiceId == root.Id && x.Depth == 1) ? .8m : .6m;
            var signals = new Signals(
                failure == null ? null : failure.At < reference ? 1m : failure.At == reference ? .5m : 0m,
                topology, severity,
                anomaly.Score == null ? null : anomaly.IsAnomaly ? 1m : 0m,
                checks.Length == 0 ? null : checks.Average(h =>
                    !h.Successful || h.Status == ServiceStatus.Down ? 1m : h.Status == ServiceStatus.Degraded ? .5m : 0m),
                anchored ? 1m : errors.Any(e => e.HasCorrelationId) ? 0m : null);
            var score = EvidenceScorer.Calculate(signals, options.Weights);
            var contrary = new List<string>();
            if (failure?.At > reference) contrary.Add("First observed failure followed the primary reference time.");
            if (checks.Any(h => h.Successful && h.Status == ServiceStatus.Operational) ||
                service.Status == ServiceStatus.Operational)
                contrary.Add("Operational health was observed during the window.");
            if (id == root.Id && evidence.Timeline.Any(t => t.EventType == "SERVICE_RECOVERED"))
                contrary.Add("The incident timeline recorded recovery during the window.");
            if (hasRelation && link.Relation == ServiceRelation.Dependent)
                contrary.Add("This service consumes the incident service and may be a symptom.");
            if (anomaly.Score != null && !anomaly.IsAnomaly)
                contrary.Add("Pre-detection volume did not meet the spike threshold.");

            var patterns = errors.Where(l => l.PatternId != null).GroupBy(l => l.PatternId!)
                .Select(g => new PatternSupport(g.Key, g.Count(), g.Select(l => l.Id).ToArray()))
                .OrderByDescending(p => p.Occurrences).ThenBy(p => p.PatternId, StringComparer.Ordinal).ToArray();
            var direct = impact.Count(x => x.Depth == 1);
            var missing = score.Factors.Where(f => f.Value == null).Select(f => f.Factor).ToList();
            if (errors.Any(l => l.PatternId == null)) missing.Add("Some error fingerprints are unavailable.");
            candidates.Add(new(service, hasRelation ? link.Relation : ServiceRelation.SharedCorrelationOnly,
                failure, score, common, direct, impact.Length - direct, impact, patterns, anomaly, baseline,
                correlated[id].Take(10).ToArray(), contrary.ToArray(), missing.ToArray(),
                $"{errors.Length} error events, {checks.Length} probes and {impact.Count(x => x.PossibleCascade)} later dependent failures."));
        }

        var ranked = candidates.OrderByDescending(c => c.Score.Total)
            .ThenByDescending(c => c.Score.CoveragePercent).ThenBy(c => c.Service.Id).ToArray();
        var leader = ranked[0];
        bool inconclusive = leader.Score.Total < 45 || leader.FirstFailure == null ||
            (leader.Score.Factors.Single(f => f.Factor == "Severity").Value == null &&
             !leader.Impact.Any(i => i.PossibleCascade)) ||
            (ranked.Length > 1 && leader.Score.Total == ranked[1].Score.Total);
        var limitations = new List<string>
        {
            "Scores measure heuristic support, not probability or confirmed causation.",
            "Paths describe potential impact. Probe times reflect sampling and do not prove propagation.",
            "Deleted edges and overwritten historical service labels cannot be reconstructed.",
            "Anomalies compare pre-detection intervals. Missing telemetry reduces coverage."
        };
        if (graph.HasCycle(token)) limitations.Add("Circular relationships make propagation direction ambiguous.");
        var hypotheses = evidence.Logs.Where(l => l.At >= evidence.From && l.UnknownComponent)
            .Select(l => new UnverifiedHypothesis(l.Id, l.At,
                "Structured log metadata references an unregistered component. Verify its identity before attribution."))
            .ToArray();
        return new(inconclusive, inconclusive ? null : leader.Service.Id,
            inconclusive ? "Inconclusive. No unique candidate has sufficient corroborating evidence."
                : "A leading suspect has corroborating evidence. Verify before attributing cause.",
            ranked, failures, hypotheses,
            [inconclusive ? "Collect additional probe and trace evidence around detection."
                : "Compare the leading service's probe chronology with dependent failures.",
             "Inspect the referenced log and pattern IDs in authorized tooling.",
             "Verify dependency direction, failover behavior and recent deployment times."], limitations.ToArray());
    }

    private static IEnumerable<Failure> Failures(AnalysisEvidence evidence)
    {
        foreach (var h in evidence.Checks)
            if (!h.Successful || h.Status is ServiceStatus.Down or ServiceStatus.Degraded)
                yield return new(h.ServiceId, h.At, h.Id, h.Status);
        foreach (var s in evidence.Services)
            if (s.StatusAt is DateTime at && s.Status is ServiceStatus.Down or ServiceStatus.Degraded)
                yield return new(s.Id, at, null, s.Status.Value);
    }

    private static (AnomalyAssessment, long?[]) Assess(AnalysisEvidence evidence, IEnumerable<LogFact> logs)
    {
        var width = (evidence.DetectedAt - evidence.From).Ticks;
        var start = evidence.From.AddTicks(-4 * width);
        var counts = new long?[5];
        foreach (var log in logs)
        {
            if (log.At < start || log.At >= evidence.DetectedAt) continue;
            var index = (int)((log.At - start).Ticks / width);
            counts[index] = (counts[index] ?? 0) + (log.Level >= LogLevel.Error ? 1 : 0);
        }
        var baseline = counts[..4];
        return (AnomalyDetector.Evaluate(counts[4], baseline, 5, 3), baseline);
    }

    private static IEnumerable<RankedLog> Correlate(AnalysisEvidence evidence,
        Dictionary<Guid, ServiceFact> services,
        Dictionary<Guid, (ServiceRelation Relation, int Depth)> relations, CancellationToken token)
    {
        EvidenceService Describe(Guid id) => new(id, services[id].Name, services[id].Environment);
        var rows = evidence.Logs.Where(l => l.At >= evidence.From && l.Level >= LogLevel.Error &&
                l.PatternId != null && services.ContainsKey(l.ServiceId))
            .Select(l => new EvidenceLog(l.Id, l.PatternId!, Describe(l.ServiceId), l.At, l.Level, l.AnchorLogId != null))
            .ToList();
        // Phase 12 expects a half-open interval. Pass only previously cutoff-filtered rows.
        return CorrelationScorer.Rank(evidence.IncidentId, Describe(evidence.PrimaryId), evidence.DetectedAt,
            evidence.From, evidence.Through.AddTicks(1), new() { PageSize = rows.Count },
            relations, rows, token).Logs.Items;
    }
}
