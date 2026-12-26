using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Realtime;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Infrastructure.Persistence;

internal static class OperationChanges
{
    // Capture original vs current values before EF accepts the save. Do not retain entity references.
    public static List<OperationEvent> Capture(OpsPilotDbContext db)
    {
        var events = new List<OperationEvent>();
        var errors = new Dictionary<Guid, int>();
        foreach (var entry in db.ChangeTracker.Entries())
        {
            var added = entry.State == EntityState.Added;
            if (entry.State == EntityState.Unchanged) continue;
            bool Changed(string property) => entry.State == EntityState.Modified &&
                entry.Property(property).IsModified &&
                !Equals(entry.Property(property).OriginalValue, entry.Property(property).CurrentValue);

            switch (entry.Entity)
            {
                case HealthCheck check when added:
                    events.Add(new(OperationType.HealthCheckCompleted, check.ServiceId, ResourceId: check.Id,
                        Status: check.Status.ToString()));
                    break;
                case MonitoredService service:
                    if (Changed(nameof(service.Status)))
                        events.Add(new(OperationType.ServiceHealthChanged, service.Id, Status: service.Status.ToString()));
                    else if (added || entry.State == EntityState.Deleted ||
                        entry.Properties.Any(p => p.IsModified && p.Metadata.Name is not
                            (nameof(service.LastCheckedAt) or nameof(service.UpdatedAt))))
                        events.Add(new(OperationType.ServiceChanged, service.Id));
                    break;
                case Incident incident:
                    var transition = incident.Status == IncidentStatus.Resolved
                        ? OperationType.IncidentResolved : OperationType.IncidentStatusChanged;
                    if (added || Changed(nameof(incident.Status)))
                        events.Add(new(added ? OperationType.IncidentCreated : transition,
                            incident.ServiceId, incident.Id, Status: incident.Status.ToString(),
                            Severity: incident.Severity.ToString()));
                    if (Changed(nameof(incident.AssignedTeam)) || Changed(nameof(incident.AssignedToUserId)))
                        events.Add(new(OperationType.IncidentAssigned, incident.ServiceId, incident.Id));
                    break;
                case Alert alert when added || Changed(nameof(alert.OccurrenceCount)):
                    events.Add(new(added ? OperationType.AlertCreated : OperationType.AlertOccurrenceUpdated,
                        alert.ServiceId, alert.IncidentId, alert.Id, Severity: alert.Severity.ToString(),
                        Count: alert.OccurrenceCount));
                    break;
                case RootCauseAnalysis analysis when added:
                    events.Add(new(OperationType.RootCauseCompleted, IncidentId: analysis.IncidentId,
                        ResourceId: analysis.Id));
                    break;
                case ApplicationLog log when added && log.Level >= LogLevel.Error:
                    errors[log.ServiceId] = errors.GetValueOrDefault(log.ServiceId) + 1;
                    break;
            }
        }
        foreach (var (serviceId, count) in errors)
            events.Add(new(OperationType.ErrorActivity, serviceId, Count: count));
        return events;
    }
}
