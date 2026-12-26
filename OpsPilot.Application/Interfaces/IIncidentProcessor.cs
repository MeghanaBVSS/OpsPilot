
using OpsPilot.Application.DTOs.Monitoring;
using OpsPilot.Domain.Entities;

namespace OpsPilot.Application.Interfaces;

public interface IIncidentProcessor
{
    Task ProcessAsync(
        MonitoredService service,
        HealthCheckResult result,
        CancellationToken cancellationToken = default);
}
