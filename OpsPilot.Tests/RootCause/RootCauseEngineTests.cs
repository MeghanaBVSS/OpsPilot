using OpsPilot.Application.DTOs.RootCause;
using OpsPilot.Application.Services.RootCause;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Tests.RootCause;

public class RootCauseEngineTests
{
    private static readonly DateTime At = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Primary = new(1,0,0,new byte[8]);
    private static readonly Guid A = new(2,0,0,new byte[8]);
    private static readonly Guid B = new(3,0,0,new byte[8]);
    private static readonly Guid C = new(4,0,0,new byte[8]);
    private static readonly RootCauseEngine Engine = new(new());
    private static EdgeFact Edge(Guid source, Guid target) => new(Guid.NewGuid(), source, target, At.AddDays(-1));
    private static ProbeFact Failed(Guid id, int minute) =>
        new(Guid.NewGuid(), id, At.AddMinutes(minute), ServiceStatus.Down, false);
    private static LogFact Error(Guid id) =>
        new(Guid.NewGuid(), id, At.AddMinutes(-2), LogLevel.Error, id.ToString());

    private static AnalysisEvidence Facts(EdgeFact[] edges, ProbeFact[] probes, params LogFact[] logs)
        => new(Guid.NewGuid(), Primary, At, At.AddMinutes(-15), At.AddMinutes(5),
            new[] { Primary, A, B, C }.Select(id => new ServiceFact(id, "Test", "Synthetic", null, null)).ToArray(),
            edges, probes, [], logs);

    [Fact]
    public void EmptyEvidenceDoesNotInventCause()
    {
        var result = Engine.Analyze(Facts([], []));
        Assert.True(result.Inconclusive);
        Assert.Null(result.SuspectedServiceId);
        Assert.Equal(0, Assert.Single(result.Candidates).Score.CoveragePercent);
    }

    [Fact]
    public void DiamondUsesShortestPathAndSeparatesObservedFromPotential()
    {
        var data = Facts([Edge(Primary,A), Edge(Primary,B), Edge(A,C), Edge(B,C)],
            [Failed(Primary,0), Failed(C,-4), Failed(A,-2)], Error(C));
        var result = Engine.Analyze(data);
        var db = result.Candidates[0];
        Assert.Equal(C, result.SuspectedServiceId);
        Assert.True(db.CommonDependency);
        Assert.Equal(2, db.DirectImpact);
        Assert.Equal(1, db.IndirectImpact);
        Assert.Equal([Primary,A,C], db.Impact.Single(i => i.ServiceId == Primary).ShortestPath);
        Assert.False(db.Impact.Single(i => i.ServiceId == B).ObservedFailure);
        Assert.Equal(2, db.Impact.Count(i => i.PossibleCascade));
        Assert.Equal([C,A,Primary], result.ObservedFailures.Select(f => f.ServiceId));
    }

    [Fact]
    public void IndependentSimultaneousFailuresTieAndOrderById()
    {
        var facts = Facts([Edge(Primary,B),Edge(Primary,A)],
            [Failed(B,-2),Failed(A,-2),Failed(Primary,0)], Error(A), Error(B));
        var result = Engine.Analyze(facts);
        var swapped = Engine.Analyze(facts with { Services = facts.Services.Reverse().ToArray() });
        Assert.Equal(result.Candidates[0].Score.Total, result.Candidates[1].Score.Total);
        Assert.Equal([A,B,Primary], result.Candidates.Select(c => c.Service.Id));
        Assert.Equal(result.Candidates.Select(c => c.Service.Id), swapped.Candidates.Select(c => c.Service.Id));
        Assert.True(result.Inconclusive);
        Assert.Null(result.SuspectedServiceId);
    }

    [Fact]
    public void EarliestFailureAloneDoesNotDetermineRank()
    {
        var data = Facts([Edge(Primary,A), Edge(Primary,B)],
            [Failed(A,-8), Failed(B,-2), Failed(Primary,0)], Error(B));
        var result = Engine.Analyze(data);
        Assert.Equal(A, result.ObservedFailures[0].ServiceId);
        Assert.Equal(B, result.SuspectedServiceId);
    }

    [Fact]
    public void CycleMissingEdgeAndDisconnectedNoiseCannotInflateImpact()
    {
        var data = Facts([Edge(Primary,A), Edge(A,Primary), Edge(A,Guid.NewGuid())],
            [Failed(A,-2),Failed(Primary,0),Failed(C,-4)], Error(C));
        var result = Engine.Analyze(data);
        Assert.DoesNotContain(result.Candidates, c => c.Service.Id == C);
        Assert.All(result.Candidates, c => Assert.Single(c.Impact));
        Assert.Contains(result.Limitations, x => x.Contains("Circular"));
    }

    [Fact]
    public void HealthyCounterevidenceAndLateFailuresAreExplicit()
    {
        var data = Facts([Edge(Primary,A)], [Failed(Primary,0),Failed(A,2),
            new(Guid.NewGuid(), A, At.AddMinutes(3), ServiceStatus.Operational, true)], Error(A));
        var suspect = Engine.Analyze(data).Candidates.Single(c => c.Service.Id == A);
        Assert.Equal(0, suspect.Score.Factors.Single(f => f.Factor == "Timing").Value);
        Assert.Equal(.5m, suspect.Score.Factors.Single(f => f.Factor == "Health").Value);
        Assert.Contains(suspect.Contradictions, x => x.Contains("Operational"));
        Assert.Contains(suspect.Contradictions, x => x.Contains("followed"));
        Assert.False(Assert.Single(suspect.Impact).PossibleCascade);
    }

    [Fact]
    public void DegradedStatusDoesNotInventProbeOrSeverityEvidence()
    {
        var facts = Facts([Edge(Primary,A)], []);
        facts.Services[1] = facts.Services[1] with { Status = ServiceStatus.Degraded, StatusAt = At.AddMinutes(-1) };
        var result = Engine.Analyze(facts);
        var candidate = result.Candidates.Single(c => c.Service.Id == A);
        Assert.Equal(ServiceStatus.Degraded, candidate.FirstFailure!.Status);
        Assert.Contains("Health", candidate.MissingEvidence);
        Assert.Contains("Severity", candidate.MissingEvidence);
        Assert.True(result.Inconclusive);
    }

    [Fact]
    public void CancellationIsHonored() =>
        Assert.Throws<OperationCanceledException>(() => Engine.Analyze(Facts([], []), new CancellationToken(true)));
}
