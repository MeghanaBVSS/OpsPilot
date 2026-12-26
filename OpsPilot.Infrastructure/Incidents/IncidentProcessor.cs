using OpsPilot.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Monitoring;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Utilities;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Incidents;

public class IncidentProcessor : IIncidentProcessor
{
    private readonly OpsPilotDbContext _context;

    public IncidentProcessor(OpsPilotDbContext context)
    {
        _context = context;
    }

    public async Task ProcessAsync(
        MonitoredService service,
        HealthCheckResult result,
        CancellationToken cancellationToken = default)
    {
        if (service.Status == ServiceStatus.Down
            && result.Status == ServiceStatus.Down)
        {
            await ProcessFailureAsync(
                service,
                result,
                cancellationToken);
        }
        else if (service.Status == ServiceStatus.Operational
                 && result.IsSuccessful)
        {
            await ProcessRecoveryAsync(
                service,
                cancellationToken);
        }
    }

    private async Task ProcessFailureAsync(
        MonitoredService service,
        HealthCheckResult result,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var fingerprint =
            AlertFingerprintGenerator.Generate(
                service.Id,
                "SERVICE_OUTAGE");

        var incident = await _context.Incidents
            .FirstOrDefaultAsync(x =>
                x.ServiceId == service.Id
                && x.IsAutomaticallyCreated
                && x.Status != IncidentStatus.Resolved
                && x.Status != IncidentStatus.Closed,
                cancellationToken);

        if (incident is null)
        {
            incident = new Incident
            {
                IncidentNumber = GenerateIncidentNumber(),
                ServiceId = service.Id,
                Title = $"{service.Name} is unavailable",
                Description =
                    "Consecutive health check failures detected.",
                Severity = DetermineSeverity(service),
                Status = IncidentStatus.Open,
                AssignedTeam = service.OwnerTeam,
                DetectedAt = now,
                IsAutomaticallyCreated = true
            };

            _context.Incidents.Add(incident);

            _context.IncidentTimelines.Add(
                new IncidentTimeline
                {
                    IncidentId = incident.Id,
                    EventType = "INCIDENT_CREATED",
                    Description =
                        "Incident automatically created after " +
                        "the configured failure threshold was reached.",
                    IsSystemGenerated = true,
                    OccurredAt = now
                });
        }

        var alert = await _context.Alerts
            .FirstOrDefaultAsync(x =>
                x.ServiceId == service.Id
                && x.IncidentId == incident.Id
                && x.Fingerprint == fingerprint
                && x.Status != AlertStatus.Resolved,
                cancellationToken);

        if (alert is null)
        {
            alert = new Alert
            {
                ServiceId = service.Id,
                IncidentId = incident.Id,
                Title = $"{service.Name} outage detected",
                Message = result.ErrorMessage
                    ?? "Health check failed.",
                Severity = incident.Severity,
                Status = AlertStatus.Active,
                Fingerprint = fingerprint,
                OccurrenceCount = 1,
                FirstOccurredAt = now,
                LastOccurredAt = now
            };

            _context.Alerts.Add(alert);

            _context.IncidentTimelines.Add(
                new IncidentTimeline
                {
                    IncidentId = incident.Id,
                    EventType = "ALERT_GENERATED",
                    Description =
                        "Automatic outage alert generated.",
                    IsSystemGenerated = true,
                    OccurredAt = now
                });
        }
        else
        {
            alert.OccurrenceCount++;
            alert.LastOccurredAt = now;
            alert.UpdatedAt = now;

            alert.Message = result.ErrorMessage
                ?? "Health check failed.";
        }
    }

    private async Task ProcessRecoveryAsync(
        MonitoredService service,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var incidents = await _context.Incidents
            .Where(x =>
                x.ServiceId == service.Id
                && x.IsAutomaticallyCreated
                && x.Status != IncidentStatus.Resolved
                && x.Status != IncidentStatus.Closed)
            .ToListAsync(cancellationToken);

        foreach (var incident in incidents)
        {
            if (!IncidentStateMachine.CanAutomaticallyResolve(
            incident.Status))
    {
        continue;
    }

            incident.Status = IncidentStatus.Resolved;
            incident.ResolvedAt = now;
            incident.UpdatedAt = now;

            incident.ResolutionNotes =
                "Automatically resolved after a successful " +
                "health check confirmed operational status.";

            var alerts = await _context.Alerts
                .Where(x =>
                    x.IncidentId == incident.Id
                    && x.Status != AlertStatus.Resolved)
                .ToListAsync(cancellationToken);

            foreach (var alert in alerts)
            {
                alert.Status = AlertStatus.Resolved;
                alert.ResolvedAt = now;
                alert.UpdatedAt = now;
            }

            _context.IncidentTimelines.Add(
                new IncidentTimeline
                {
                    IncidentId = incident.Id,
                    EventType = "SERVICE_RECOVERED",
                    Description =
                        $"{service.Name} returned to " +
                        "operational status.",
                    IsSystemGenerated = true,
                    OccurredAt = now
                });

            _context.IncidentTimelines.Add(
                new IncidentTimeline
                {
                    IncidentId = incident.Id,
                    EventType = "INCIDENT_RESOLVED",
                    Description =
                        "Incident automatically resolved " +
                        "by the monitoring engine.",
                    IsSystemGenerated = true,
                    OccurredAt = now
                });
        }
    }

    private static IncidentSeverity DetermineSeverity(
        MonitoredService service)
    {
        if (service.Environment.Equals(
            "Production",
            StringComparison.OrdinalIgnoreCase))
        {
            return IncidentSeverity.Critical;
        }

        return IncidentSeverity.High;
    }

    private static string GenerateIncidentNumber()
    {
        return $"INC-{DateTime.UtcNow:yyyyMMdd}-" +
               $"{Guid.NewGuid():N}";
    }
}
