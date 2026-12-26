
using OpsPilot.Application.DTOs.MonitoredServices;

namespace OpsPilot.Application.Interfaces;

public interface IMonitoredServiceManager
{
    Task<IReadOnlyList<MonitoredServiceDto>> GetAllAsync(
        CancellationToken cancellationToken = default);

    Task<MonitoredServiceDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<MonitoredServiceDto> CreateAsync(
        CreateMonitoredServiceDto dto,
        CancellationToken cancellationToken = default);

    Task<MonitoredServiceDto?> UpdateAsync(
        Guid id,
        UpdateMonitoredServiceDto dto,
        CancellationToken cancellationToken = default);

    Task<MonitoredServiceDto?> ToggleAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}
