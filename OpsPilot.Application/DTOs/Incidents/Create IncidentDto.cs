
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Incidents;

public class IncidentDto
{
    public Guid Id { get; set; }

    public string IncidentNumber { get; set; } = string.Empty;

    public Guid ServiceId { get; set; }

    public string ServiceName { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public IncidentSeverity Severity { get; set; }

    public IncidentStatus Status { get; set; }

    public string? AssignedTeam { get; set; }

    public DateTime DetectedAt { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public string? ResolutionNotes { get; set; }

    public bool IsAutomaticallyCreated { get; set; }

    public int AlertCount { get; set; }

    public long? ResolutionTimeSeconds { get; set; }
}
