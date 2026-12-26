using OpsPilot.Domain.Common;

namespace OpsPilot.Domain.Entities;

public sealed class CopilotConversation : BaseEntity
{
    public Guid IncidentId { get; set; }
    public string? OwnerUserId { get; set; }
    public Guid DataVersion { get; set; } = Guid.NewGuid();
    public int TurnCount { get; set; }
}
