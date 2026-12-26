
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpsPilot.Application.Interfaces;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Monitoring;

public class HealthMonitoringWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;

    private readonly ILogger<HealthMonitoringWorker> _logger;

    public HealthMonitoringWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<HealthMonitoringWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "OpsPilot Monitoring Engine started.");

        using var timer =
            new PeriodicTimer(TimeSpan.FromSeconds(5));

        try
        {
            do
            {
                try
                {
                    await MonitorServicesAsync(stoppingToken);
                }
                catch (Exception ex)
                    when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(
                        ex,
                        "Error during monitoring cycle.");
                }
            }
            while (await timer.WaitForNextTickAsync(
                stoppingToken));
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }

        _logger.LogInformation(
            "OpsPilot Monitoring Engine stopped.");
    }

    private async Task MonitorServicesAsync(
        CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var context = scope.ServiceProvider
            .GetRequiredService<OpsPilotDbContext>();

        var executor = scope.ServiceProvider
            .GetRequiredService<IHealthCheckExecutor>();

        // NEW: Retrieve incident processor
        var incidentProcessor = scope.ServiceProvider
            .GetRequiredService<IIncidentProcessor>();

        var services = await context.MonitoredServices
            .Where(x => x.IsActive
                && x.HealthCheckUrl != null
                && x.HealthCheckUrl != "")
            .ToListAsync(cancellationToken);

        foreach (var service in services)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = DateTime.UtcNow;

            var isDue =
                !service.LastCheckedAt.HasValue
                || service.LastCheckedAt.Value
                    .AddSeconds(service.CheckIntervalSeconds)
                    <= now;

            if (!isDue)
                continue;

            var result = await executor.ExecuteAsync(
                service,
                cancellationToken);

            var healthCheck = new HealthCheck
            {
                ServiceId = service.Id,
                Status = result.Status,
                IsSuccessful = result.IsSuccessful,
                ResponseTimeMs = result.ResponseTimeMs,
                HttpStatusCode = result.HttpStatusCode,
                ErrorMessage = result.ErrorMessage,
                CheckedAt = result.CheckedAt
            };

            var newStatus = result.Status;

            if (result.Status == ServiceStatus.Down)
            {
                var previousChecks = await context.HealthChecks
                    .Where(x =>
                        x.ServiceId == service.Id)
                    .OrderByDescending(x => x.CheckedAt)
                    .ThenByDescending(x => x.Id)
                    .Take(Math.Max(
                        0, service.FailureThreshold - 1))
                    .ToListAsync(cancellationToken);

                var consecutiveFailures = 1;

                foreach (var previous in previousChecks)
                {
                    if (previous.Status != ServiceStatus.Down)
                        break;

                    consecutiveFailures++;
                }

                newStatus =
                    consecutiveFailures >= service.FailureThreshold
                    ? ServiceStatus.Down
                    : ServiceStatus.Degraded;
            }

            context.HealthChecks.Add(healthCheck);

            if (service.Status != newStatus)
            {
                service.Status = newStatus;
                service.LastStatusChangedAt = DateTime.UtcNow;
            }

            service.LastCheckedAt = DateTime.UtcNow;
            service.UpdatedAt = DateTime.UtcNow;

            // NEW: Process automatic incidents and alerts
            await incidentProcessor.ProcessAsync(
                service,
                result,
                cancellationToken);

            // Save health checks, incidents, alerts and timeline
            await context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Service: {ServiceName} | " +
                "Status: {Status} | " +
                "Response: {ResponseTime} ms | " +
                "HTTP: {HttpStatusCode}",
                service.Name,
                service.Status,
                result.ResponseTimeMs,
                result.HttpStatusCode);
        }
    }
}
