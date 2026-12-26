
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Incidents;

public class IncidentAlertDto
{
    public Guid Id { get; set; }

    public Guid ServiceId { get; set; }

    public Guid? IncidentId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Message { get; set; }

    public IncidentSeverity Severity { get; set; }

    public AlertStatus Status { get; set; }

    public string Fingerprint { get; set; } = string.Empty;

    public int OccurrenceCount { get; set; }

    public DateTime FirstOccurredAt { get; set; }

    public DateTime LastOccurredAt { get; set; }

    public DateTime? ResolvedAt { get; set; }
}
