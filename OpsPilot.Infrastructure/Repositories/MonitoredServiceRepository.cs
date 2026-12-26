
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Interfaces;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Repositories;

public class MonitoredServiceRepository
    : IMonitoredServiceRepository
{
    private readonly OpsPilotDbContext _context;

    public MonitoredServiceRepository(
        OpsPilotDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<MonitoredService>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        return await _context.MonitoredServices
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<MonitoredService?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return await _context.MonitoredServices
            .FirstOrDefaultAsync(
                x => x.Id == id,
                cancellationToken);
    }

    public async Task<bool> ExistsAsync(
        string name,
        string environment,
        Guid? excludeId = null,
        CancellationToken cancellationToken = default)
    {
        return await _context.MonitoredServices
            .AnyAsync(x =>
                x.Name == name &&
                x.Environment == environment &&
                (!excludeId.HasValue ||
                 x.Id != excludeId.Value),
                cancellationToken);
    }

    public async Task AddAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default)
    {
        await _context.MonitoredServices
            .AddAsync(service, cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default)
    {
        _context.MonitoredServices.Remove(service);

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> HasRelatedRecordsAsync(
        Guid serviceId,
        CancellationToken cancellationToken = default)
    {
        return await _context.HealthChecks.AnyAsync(
                   x => x.ServiceId == serviceId,
                   cancellationToken)

            || await _context.Incidents.AnyAsync(
                   x => x.ServiceId == serviceId,
                   cancellationToken)

            || await _context.Alerts.AnyAsync(
                   x => x.ServiceId == serviceId,
                   cancellationToken)

            || await _context.ApplicationLogs.AnyAsync(
                   x => x.ServiceId == serviceId,
                   cancellationToken)

            || await _context.ServiceDependencies.AnyAsync(
                   x => x.ServiceId == serviceId ||
                        x.DependsOnServiceId == serviceId,
                   cancellationToken)

            || await _context.RootCauseAnalyses.AnyAsync(
                   x => x.SuspectedServiceId == serviceId,
                   cancellationToken);
    }
}
