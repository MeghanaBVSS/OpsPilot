
using OpsPilot.Domain.Common;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Domain.Entities;

public class Incident : BaseEntity
{
    public string IncidentNumber { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public IncidentSeverity Severity { get; set; }
        = IncidentSeverity.Medium;

    public IncidentStatus Status { get; set; }
        = IncidentStatus.Open;

    public Guid ServiceId { get; set; }

    public string? AssignedToUserId { get; set; }

    public string? AssignedTeam { get; set; }

    public DateTime DetectedAt { get; set; }
        = DateTime.UtcNow;

    public DateTime? AcknowledgedAt { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public string? RootCause { get; set; }

    public string? ResolutionNotes { get; set; }

    public bool IsAutomaticallyCreated { get; set; }

    public MonitoredService Service { get; set; } = null!;

    public ICollection<Alert> Alerts { get; set; }
        = new List<Alert>();

    public ICollection<IncidentTimeline> Timeline { get; set; }
        = new List<IncidentTimeline>();
}
