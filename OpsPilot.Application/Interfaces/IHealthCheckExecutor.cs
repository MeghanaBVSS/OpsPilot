
using OpsPilot.Application.DTOs.Monitoring;
using OpsPilot.Domain.Entities;

namespace OpsPilot.Application.Interfaces;

public interface IHealthCheckExecutor
{
    Task<HealthCheckResult> ExecuteAsync(
        MonitoredService service,
        CancellationToken cancellationToken = default);
}
