
using OpsPilot.Domain.Entities;

namespace OpsPilot.Application.Interfaces;

public interface IMonitoredServiceRepository
{
    Task<IReadOnlyList<MonitoredService>> GetAllAsync(
        CancellationToken cancellationToken = default);

    Task<MonitoredService?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(
        string name,
        string environment,
        Guid? excludeId = null,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default);

    Task<bool> HasRelatedRecordsAsync(
        Guid serviceId,
        CancellationToken cancellationToken = default);
}
