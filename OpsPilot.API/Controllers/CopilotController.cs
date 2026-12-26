using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.API.Middleware;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Operate)]
[ApiController]
[Route("api/copilot")]
[ServiceFilter(typeof(LocalCopilotFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CopilotController(ICopilotManager manager) : ControllerBase
{
    [HttpGet("conversations")]
    public Task<List<ConversationDto>> List([FromServices] IWorkspace workspace, [FromQuery] Guid incidentId,
        [FromQuery] PageQuery page, CancellationToken token) =>
        workspace.ConversationsAsync(incidentId, page.Offset(), page.PageSize, token);

    [HttpPost("conversations")]
    public async Task<ActionResult<ConversationDto>> Create(StartConversation request, CancellationToken token)
    {
        var result = await manager.CreateAsync(request.IncidentId, token);
        return result == null ? NotFound() : CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpGet("conversations/{id:guid}")]
    public async Task<ActionResult<ConversationDto>> Get(Guid id, CancellationToken token)
    {
        var result = await manager.FindAsync(id, token);
        return result == null ? NotFound() : Ok(result);
    }

    [HttpPost("conversations/{id:guid}/messages")]
    [RequestSizeLimit(8192)]
    public async Task<ActionResult<TurnDto>> Ask(Guid id, AskCopilot request, CancellationToken token)
    {
        var turn = await manager.AskAsync(id, request.Question, token);
        return turn == null ? NotFound() : Ok(turn);
    }

    [HttpGet("conversations/{id:guid}/messages")]
    public async Task<ActionResult<PagedResult<TurnDto>>> History(Guid id, [FromQuery] PageQuery page,
        CancellationToken token)
    {
        var history = await manager.HistoryAsync(id, page, token);
        return history == null ? NotFound() : Ok(history);
    }

    [HttpPost("~/api/incidents/{incidentId:guid}/copilot/summary")]
    public Task<ActionResult<CopilotResponse>> Summary(Guid incidentId, CancellationToken token) =>
        Generate(incidentId, CopilotTask.Summary, token);

    [HttpPost("~/api/incidents/{incidentId:guid}/copilot/explain-root-cause")]
    public Task<ActionResult<CopilotResponse>> Explain(Guid incidentId, CancellationToken token) =>
        Generate(incidentId, CopilotTask.RootCause, token);

    [HttpPost("~/api/incidents/{incidentId:guid}/copilot/troubleshooting")]
    public Task<ActionResult<CopilotResponse>> Troubleshoot(Guid incidentId, CancellationToken token) =>
        Generate(incidentId, CopilotTask.Troubleshooting, token);

    [Authorize(Policy = Policies.Manage)]
    [HttpPost("~/api/incidents/{incidentId:guid}/copilot/postmortem")]
    public Task<ActionResult<CopilotResponse>> Postmortem(Guid incidentId, CancellationToken token) =>
        Generate(incidentId, CopilotTask.Postmortem, token);

    [Authorize(Policy = Policies.Manage)]
    [HttpPost("handover")]
    public Task<ActionResult<CopilotResponse>> Handover(CancellationToken token) =>
        Generate(null, CopilotTask.Handover, token);

    private async Task<ActionResult<CopilotResponse>> Generate(Guid? id, CopilotTask task, CancellationToken token)
    {
        var result = await manager.GenerateAsync(id, task, token);
        return result == null ? NotFound() : Ok(result);
    }
}
