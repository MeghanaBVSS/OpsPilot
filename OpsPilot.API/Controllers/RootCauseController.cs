using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.DTOs.RootCause;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Operate)]
[ApiController]
[Route("api/incidents/{incidentId:guid}/root-cause")]
public sealed class RootCauseController(IRootCauseManager manager) : ControllerBase
{
    [HttpPost("analyze")]
    public async Task<ActionResult<AnalysisResult>> Analyze(Guid incidentId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AnalysisRequest? request, CancellationToken token)
    {
        var outcome = await manager.AnalyzeAsync(incidentId, request ?? new(), token);
        if (outcome == null) return NotFound();
        var (analysis, created) = outcome.Value;
        if (!created) return Ok(analysis);
        return CreatedAtAction(nameof(Get), new { analysisId = analysis.AnalysisId }, analysis);
    }

    [HttpGet("latest")]
    public async Task<ActionResult<AnalysisResult>> Latest(Guid incidentId, CancellationToken token)
    {
        var result = await manager.LatestAsync(incidentId, token);
        return result == null ? NotFound() : Ok(result);
    }

    [HttpGet("history")]
    public async Task<ActionResult<PagedResult<AnalysisSummary>>> History(
        Guid incidentId, [FromQuery] PageQuery page, CancellationToken token)
    {
        var result = await manager.HistoryAsync(incidentId, page, token);
        return result == null ? NotFound() : Ok(result);
    }

    [HttpGet("~/api/root-cause/{analysisId:guid}")]
    public async Task<ActionResult<AnalysisResult>> Get(Guid analysisId, CancellationToken token)
    {
        var result = await manager.GetAsync(analysisId, token);
        return result == null ? NotFound() : Ok(result);
    }
}
