using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Domain.Enums;
using OpsPilot.Domain.Rules;

namespace OpsPilot.Application.Services;

public static class CorrelationScorer
{
    public static Dictionary<Guid, (ServiceRelation Relation, int Depth)> Relations(
        Guid root, IReadOnlyList<(Guid From, Guid To)> edges, CancellationToken token)
    {
        var links = new Dictionary<Guid, (ServiceRelation Relation, int Depth)>
        {
            [root] = (ServiceRelation.IncidentService, 0)
        };
        // Reverse the edges for BFS toward the services the incident service consumes.
        foreach (var step in new DependencyGraph(edges.Select(e => (e.To, e.From))).FindDependents(root, token))
            links[step.ServiceId] = (ServiceRelation.Dependency, step.Depth);
        foreach (var step in new DependencyGraph(edges).FindDependents(root, token))
            if (!links.TryGetValue(step.ServiceId, out var old) || step.Depth < old.Depth)
                links[step.ServiceId] = (ServiceRelation.Dependent, step.Depth);
        return links;
    }

    public static IncidentEvidenceDto Rank(Guid incidentId, EvidenceService service,
        DateTime detected, DateTime from, DateTime to, CorrelationQuery query,
        IReadOnlyDictionary<Guid, (ServiceRelation Relation, int Depth)> links,
        IReadOnlyList<EvidenceLog> events, CancellationToken token)
    {
        var logs = new List<RankedLog>();
        var patterns = new List<RankedPattern>();
        var candidates = events.Where(e => e.LoggedAt >= from && e.LoggedAt < to &&
            (links.ContainsKey(e.Service.Id) || e.SharedCorrelationId));
        foreach (var group in candidates.GroupBy(e => e.PatternId))
        {
            token.ThrowIfCancellationRequested();
            var count = group.Count();
            var ranked = new List<RankedLog>(count);
            foreach (var log in group)
            {
                var related = links.TryGetValue(log.Service.Id, out var link);
                var relation = related ? link.Relation : ServiceRelation.SharedCorrelationOnly;
                var proximity = relation switch
                {
                    ServiceRelation.IncidentService => 40,
                    ServiceRelation.Dependency or ServiceRelation.Dependent => Math.Max(5, 30 - 5 * link.Depth),
                    _ => 0
                };
                var span = log.LoggedAt < detected ? detected - from : to - detected;
                var distance = (log.LoggedAt - detected).Duration();
                var time = (int)Math.Round(20 * (1 - distance.TotalSeconds / span.TotalSeconds));
                var severity = log.Level == LogLevel.Critical ? 15 : 10;
                var repeat = Math.Min(10, 2 * (count - 1));
                var shared = log.SharedCorrelationId ? 15 : 0;
                var score = proximity + time + severity + repeat + shared;
                var explanation = $"{relation} +{proximity}, time proximity +{time}, {log.Level} +{severity}, frequency +{repeat}, shared correlation +{shared}.";
                ranked.Add(new(log, relation, related ? link.Depth : null, count, score, explanation));
            }
            var best = Order(ranked).Take(10).ToArray();
            patterns.Add(new(group.Key, best[0].Observed.Service, count, group.Min(e => e.LoggedAt),
                group.Max(e => e.LoggedAt), group.Max(e => e.Level), best[0].RelevanceScore,
                "Highest-ranked supporting log. " + best[0].Explanation, best.Select(e => e.Observed.LogId).ToArray()));
            logs.AddRange(ranked);
        }
        return new(incidentId, service, detected, from, to, Page(Order(logs), logs.Count, query),
            Page(patterns.OrderByDescending(p => p.RelevanceScore).ThenByDescending(p => p.Occurrences)
                .ThenBy(p => p.PatternId, StringComparer.Ordinal), patterns.Count, query));
    }

    private static IEnumerable<RankedLog> Order(IEnumerable<RankedLog> rows) =>
        rows.OrderByDescending(r => r.RelevanceScore).ThenByDescending(r => r.Observed.LoggedAt)
            .ThenBy(r => r.Observed.LogId);

    private static PagedResult<T> Page<T>(IEnumerable<T> rows, int total, PageQuery query) => new()
    {
        Items = rows.Skip(query.Offset()).Take(query.PageSize).ToList(),
        TotalCount = total, PageNumber = query.PageNumber, PageSize = query.PageSize
    };
}
