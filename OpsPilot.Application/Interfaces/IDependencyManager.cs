using OpsPilot.Application.DTOs.Dependencies;

namespace OpsPilot.Application.Interfaces;

public interface IDependencyManager
{
    Task<DependencyDto?> CreateAsync(CreateDependencyDto request, CancellationToken token);
    Task<IReadOnlyList<DependencyDto>> GetAllAsync(CancellationToken token);
    Task<DependencyDto?> GetByIdAsync(Guid id, CancellationToken token);
    Task<bool> DeleteAsync(Guid id, CancellationToken token);
    Task<DependencyGraphDto> GetGraphAsync(CancellationToken token);
    Task<IReadOnlyList<DependencyStepDto>?> GetChainsAsync(Guid serviceId, CancellationToken token);
    Task<BlastRadiusDto?> GetBlastRadiusAsync(Guid serviceId, CancellationToken token);
}
