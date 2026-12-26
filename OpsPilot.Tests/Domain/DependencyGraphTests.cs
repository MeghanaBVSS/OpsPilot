using OpsPilot.Domain.Rules;

namespace OpsPilot.Tests.Domain;

public class DependencyGraphTests
{
    private readonly Guid a = Guid.NewGuid();
    private readonly Guid b = Guid.NewGuid();
    private readonly Guid c = Guid.NewGuid();
    private readonly Guid d = Guid.NewGuid();
    private readonly Guid isolated = Guid.NewGuid();

    [Fact]
    public void EmptyGraphHasNoImpactsOrCycles()
    {
        var graph = new DependencyGraph([]);
        Assert.Empty(graph.FindDependents(a));
        Assert.False(graph.HasCycle());
        Assert.True(graph.WouldCreateCycle(a, a));
        Assert.Equal(a, Assert.Single(graph.Explore(a)).ServiceId);
    }

    [Fact]
    public void ReverseBfsSkipsUnrelatedComponentsAndDoesNotFollowOutgoingEdges()
    {
        var graph = new DependencyGraph([(a,b), (b,c), (d,isolated)]);
        Assert.Empty(graph.FindDependents(a));
        Assert.Equal(a, Assert.Single(graph.FindDependents(b)).ServiceId);
        var impacts = graph.FindDependents(c).ToArray();
        Assert.Equal([b,a], impacts.Select(x => x.ServiceId));
        Assert.Equal([1,2], impacts.Select(x => x.Depth));
        Assert.Equal([a,b,c], impacts[1].PathToRoot());
    }

    [Fact]
    public void DiamondAndRepeatedEdgesYieldOneDeterministicShortestPath()
    {
        var graph = new DependencyGraph([(a,b), (a,c), (b,d), (b,d), (c,d)]);
        var visits = graph.FindDependents(d).ToArray();
        Assert.Equal([b,c,a], visits.Select(x => x.ServiceId));
        Assert.Equal([a,b,d], visits.Last().PathToRoot());
        Assert.False(graph.HasCycle());
        Assert.False(graph.WouldCreateCycle(b,c));
        Assert.True(graph.WouldCreateCycle(d,a));
    }

    [Fact]
    public void DirectPathWinsEvenWhenLongerPathAppearsFirst()
    {
        var graph = new DependencyGraph([(a,b), (b,c), (a,c)]);
        var visit = Assert.Single(graph.FindDependents(c), v => v.ServiceId == a);
        Assert.Equal(1, visit.Depth);
        Assert.Equal([a,c], visit.PathToRoot());
        Assert.False(graph.HasCycle());
    }

    [Fact]
    public void DfsExploresEachBranchBeforeResumingParent()
    {
        var graph = new DependencyGraph([(a,b), (a,c), (b,d), (c,d)]);
        var visits = graph.Explore(a).ToArray();
        Assert.Equal([a,b,d,c], visits.Select(x => x.ServiceId));
        Assert.Equal([0,1,2,1], visits.Select(x => x.Depth));
        Assert.Same(visits[1], visits[2].Parent);
        Assert.Same(visits[0], visits[3].Parent);
    }

    [Fact]
    public void ExistingCycleInAnotherComponentDoesNotBlockUnrelatedEdges()
    {
        var graph = new DependencyGraph([(isolated,d), (a,b), (b,c), (c,a)]);
        Assert.True(graph.HasCycle());
        Assert.False(graph.WouldCreateCycle(d,a));
        Assert.True(graph.WouldCreateCycle(d,isolated));
        Assert.Equal([a,b,c], graph.Explore(a).Select(x => x.ServiceId));
        Assert.Equal([c,b], graph.FindDependents(a).Select(x => x.ServiceId));
    }

    [Fact]
    public void SelfLoopIsDetectedWithoutCountingRoot()
    {
        var graph = new DependencyGraph([(a,a)]);
        Assert.True(graph.HasCycle());
        Assert.Empty(graph.FindDependents(a));
        Assert.Single(graph.Explore(a));
    }

    [Fact]
    public void LongChainUsesNoRecursiveCalls()
    {
        var ids = Enumerable.Range(0, 20000).Select(_ => Guid.NewGuid()).ToArray();
        var graph = new DependencyGraph(ids.Zip(ids.Skip(1)));
        Assert.False(graph.HasCycle());
        Assert.True(graph.WouldCreateCycle(ids[^1], ids[0]));
        Assert.Equal(ids.Length - 1, graph.Explore(ids[0]).Last().Depth);
        Assert.Equal(ids, graph.FindDependents(ids[^1]).Last().PathToRoot());
    }
}
