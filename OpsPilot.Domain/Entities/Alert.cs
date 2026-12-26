
using OpsPilot.Domain.Common;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Domain.Entities;

public class Alert : BaseEntity
{
    public Guid ServiceId { get; set; }

    public Guid? IncidentId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public IncidentSeverity Severity { get; set; }

    public AlertStatus Status { get; set; }
        = AlertStatus.Active;

    public string Fingerprint { get; set; } = string.Empty;

    public int OccurrenceCount { get; set; } = 1;

    public DateTime FirstOccurredAt { get; set; }
        = DateTime.UtcNow;

    public DateTime LastOccurredAt { get; set; }
        = DateTime.UtcNow;

    public DateTime? ResolvedAt { get; set; }

    public MonitoredService Service { get; set; } = null!;

    public Incident? Incident { get; set; }
}
