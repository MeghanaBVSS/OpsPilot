using OpsPilot.Application.DTOs.Dependencies;
using OpsPilot.Domain.Rules;

namespace OpsPilot.Application.Services;

/// <summary>Read-only analysis of one topology and its last observed service states.</summary>
public sealed class DependencyAnalysis(
    IReadOnlyDictionary<Guid, ServiceNodeDto> services, DependencyGraph graph)
{
    public IReadOnlyList<DependencyStepDto>? GetChains(Guid serviceId, CancellationToken token = default)
    {
        if (!services.ContainsKey(serviceId)) return null;

        return graph.Explore(serviceId, token)
            .Select(step => new DependencyStepDto(
                services[step.ServiceId], step.Parent?.ServiceId, step.Depth))
            .ToList();
    }

    public BlastRadiusDto? GetBlastRadius(Guid serviceId, CancellationToken token = default)
    {
        if (!services.TryGetValue(serviceId, out var failed)) return null;

        var impacts = new List<PotentialImpactDto>();
        var direct = 0;
        var maxDepth = 0;
        foreach (var visit in graph.FindDependents(serviceId, token))
        {
            if (visit.Depth == 1) direct++;
            maxDepth = Math.Max(maxDepth, visit.Depth);
            // Share parent links until serialization instead of eagerly copying every path.
            impacts.Add(new(services[visit.ServiceId], visit.Depth, visit.PathToRoot()));
        }

        return new(failed, impacts, direct, impacts.Count - direct, maxDepth);
    }
}
