using OpsPilot.Domain.Common;

namespace OpsPilot.Domain.Entities;

// One atomic exchange. The parent is the sole authority for the incident and future owner.
public sealed class CopilotTurn : BaseEntity
{
    public Guid ConversationId { get; set; }
    public int Sequence { get; set; }
    public string Question { get; set; } = "";
    public string Topic { get; set; } = "";
    public string AnswerJson { get; set; } = "";
}
