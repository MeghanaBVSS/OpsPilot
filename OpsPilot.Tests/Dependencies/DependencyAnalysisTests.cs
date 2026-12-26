using OpsPilot.Application.DTOs.Dependencies;
using OpsPilot.Application.Services;
using OpsPilot.Domain.Enums;
using OpsPilot.Domain.Rules;

namespace OpsPilot.Tests.Dependencies;

public class DependencyAnalysisTests
{
    private static ServiceNodeDto Node(ServiceStatus status = ServiceStatus.Unknown) =>
        new(Guid.NewGuid(), "Test", "Test", ServiceType.RestApi, true, status, null);

    [Fact]
    public void UnknownRootsReturnNoAnalysis()
    {
        var analysis = new DependencyAnalysis(new Dictionary<Guid, ServiceNodeDto>(), new DependencyGraph([]));
        Assert.Null(analysis.GetBlastRadius(Guid.NewGuid()));
        Assert.Null(analysis.GetChains(Guid.Empty));
    }

    [Fact]
    public void IsolatedServiceHasZeroCountsAndDepth()
    {
        var service = Node();
        var analysis = new DependencyAnalysis(new[] { service }.ToDictionary(s => s.Id), new DependencyGraph([]));
        var result = analysis.GetBlastRadius(service.Id)!;
        Assert.Equal(service, result.FailedService);
        Assert.Empty(result.PotentiallyImpactedServices);
        Assert.Equal(0, result.TotalImpactCount);
        Assert.Equal(0, result.DirectImpactCount);
        Assert.Equal(0, result.IndirectImpactCount);
        Assert.Equal(0, result.MaxDepth);
        Assert.Null(Assert.Single(analysis.GetChains(service.Id)!).ParentServiceId);
    }

    [Fact]
    public void DiamondWithCycleCountsUniqueServicesAndPreservesObservedStatus()
    {
        var root = Node(ServiceStatus.Operational);
        var left = Node(ServiceStatus.Degraded);
        var right = Node(ServiceStatus.Down);
        var client = Node(ServiceStatus.Operational);
        var gateway = Node();
        var services = new[] { root, left, right, client, gateway, Node() }.ToDictionary(s => s.Id);
        var analysis = new DependencyAnalysis(services, new DependencyGraph([
            (left.Id, root.Id), (right.Id, root.Id), (client.Id, left.Id),
            (client.Id, right.Id), (gateway.Id, client.Id), (root.Id, gateway.Id)
        ]));
        var result = analysis.GetBlastRadius(root.Id)!;
        Assert.Equal(ServiceStatus.Operational, result.FailedService.ObservedStatus);
        Assert.Equal(2, result.DirectImpactCount);
        Assert.Equal(2, result.IndirectImpactCount);
        Assert.Equal(4, result.TotalImpactCount);
        Assert.Equal(3, result.MaxDepth);
        Assert.Equal([1,1,2,3], result.PotentiallyImpactedServices.Select(i => i.Depth));
        Assert.Equal(ServiceStatus.Operational, result.PotentiallyImpactedServices[2].Service.ObservedStatus);
        Assert.Equal([gateway.Id, client.Id, left.Id, root.Id],
            result.PotentiallyImpactedServices.Last().ShortestDependencyPath);
    }

    [Fact]
    public void CancelledAnalysisStopsTraversal()
    {
        var root = Node();
        var analysis = new DependencyAnalysis(new[] { root }.ToDictionary(s => s.Id), new DependencyGraph([]));
        var token = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => analysis.GetBlastRadius(root.Id, token));
        Assert.Throws<OperationCanceledException>(() => analysis.GetChains(root.Id, token));
    }
}
