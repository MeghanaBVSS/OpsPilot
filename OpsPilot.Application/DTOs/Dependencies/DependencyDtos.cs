using System.ComponentModel.DataAnnotations;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Dependencies;

public sealed class CreateDependencyDto
{
    public Guid ServiceId { get; init; }
    public Guid DependsOnServiceId { get; init; }
    public bool IsCritical { get; init; } = true;

    [StringLength(1000)]
    public string? Description { get; init; }
}

public sealed record DependencyDto(
    Guid Id, Guid ServiceId, Guid DependsOnServiceId, bool IsCritical, string? Description);

public sealed record ServiceNodeDto(
    Guid Id, string Name, string Environment, ServiceType ServiceType,
    bool IsActive, ServiceStatus ObservedStatus, DateTime? LastCheckedAt);

public sealed record DependencyGraphDto(
    IReadOnlyList<ServiceNodeDto> Nodes, IReadOnlyList<DependencyDto> Edges, bool HasCycle);

public sealed record DependencyStepDto(ServiceNodeDto Service, Guid? ParentServiceId, int Depth);

public sealed record PotentialImpactDto(
    ServiceNodeDto Service, int Depth, IEnumerable<Guid> ShortestDependencyPath);

public sealed record BlastRadiusDto(
    ServiceNodeDto FailedService, IReadOnlyList<PotentialImpactDto> PotentiallyImpactedServices,
    int DirectImpactCount, int IndirectImpactCount, int MaxDepth)
{
    public int TotalImpactCount => PotentiallyImpactedServices.Count;
}
