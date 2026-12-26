
using OpsPilot.Domain.Common;

namespace OpsPilot.Domain.Entities;

public class IncidentTimeline : BaseEntity
{
    public Guid IncidentId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string? PerformedByUserId { get; set; }

    public bool IsSystemGenerated { get; set; }

    public DateTime OccurredAt { get; set; }
        = DateTime.UtcNow;

    public Incident Incident { get; set; } = null!;
}
