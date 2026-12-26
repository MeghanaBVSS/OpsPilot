using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.DTOs.Intelligence;

namespace OpsPilot.Application.Interfaces;

public interface ICopilotManager
{
    Task<ConversationDto?> CreateAsync(Guid incidentId, CancellationToken token);
    Task<ConversationDto?> FindAsync(Guid id, CancellationToken token);
    Task<PagedResult<TurnDto>?> HistoryAsync(Guid id, PageQuery page, CancellationToken token);
    Task<TurnDto?> AskAsync(Guid id, string question, CancellationToken token);
    Task<CopilotResponse?> GenerateAsync(Guid? incidentId, CopilotTask task, CancellationToken token);
}
