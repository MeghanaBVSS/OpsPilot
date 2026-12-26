
namespace OpsPilot.Application.DTOs.Incidents;

public class IncidentTimelineDto
{
    public Guid Id { get; set; }

    public Guid IncidentId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public bool IsSystemGenerated { get; set; }

    public DateTime OccurredAt { get; set; }
}
