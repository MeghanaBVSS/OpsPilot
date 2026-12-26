using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Services;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Tests.Intelligence;

public class CorrelationTests
{
    private static EvidenceService Service() => new(Guid.NewGuid(), "Synthetic", "Test");

    [Fact]
    public void BothDirectionsUseShortestDepthEvenWithLegacyCycles()
    {
        var root = Service().Id;
        var db = Service().Id;
        var client = Service().Id;
        var cache = Service().Id;
        var links = CorrelationScorer.Relations(root,
            [(root,db), (client,root), (db,cache), (root,cache), (cache,db)], default);
        Assert.Equal((ServiceRelation.IncidentService, 0), links[root]);
        Assert.Equal((ServiceRelation.Dependency, 1), links[cache]);
        Assert.Equal((ServiceRelation.Dependent, 1), links[client]);
        Assert.Equal(4, links.Count);
    }

    [Fact]
    public void ScoresExplainObservedAndInferredEvidenceAndExcludeUnrelatedRows()
    {
        var root = Service();
        var other = Service();
        var db = Service();
        var at = DateTime.UtcNow;
        var links = CorrelationScorer.Relations(root.Id, [(root.Id, db.Id)], default);
        EvidenceLog Log(EvidenceService s, int minutes, bool match = false) =>
            new(Guid.NewGuid(), s.Id.ToString(), s, at.AddMinutes(minutes), LogLevel.Critical, match);
        var result = CorrelationScorer.Rank(Guid.NewGuid(), root, at, at.AddMinutes(-10), at.AddMinutes(10),
            new(), links, [Log(root, 0, true), Log(root, -10), Log(root, 10), Log(db, 0), Log(other, 0), Log(other, 0, true)], default);
        Assert.Equal(4, result.Logs.TotalCount);
        Assert.Equal(3, result.Patterns.TotalCount);
        Assert.Equal(92, result.Logs.Items[0].RelevanceScore);
        Assert.Equal(2, result.Patterns.Items[0].SupportingLogIds.Count);
        Assert.Equal(60, result.Logs.Items.Single(x => x.Relation == ServiceRelation.Dependency).RelevanceScore);
        Assert.Equal(ServiceRelation.SharedCorrelationOnly, result.Logs.Items.Last().Relation);
        Assert.Contains("frequency +2", result.Patterns.Items[0].Explanation);
    }
}
