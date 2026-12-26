using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Operate)]
[ApiController]
[Route("api/incidents/{id:guid}")]
public sealed class IncidentEvidenceController(IIncidentCorrelation correlation) : ControllerBase
{
    [HttpGet("logs")]
    public async Task<ActionResult<PagedResult<RankedLog>>> Logs(
        Guid id, [FromQuery] CorrelationQuery query, CancellationToken token)
    {
        var result = await correlation.GetAsync(id, query, token);
        return result == null ? NotFound() : Ok(result.Logs);
    }

    [HttpGet("error-patterns")]
    public async Task<ActionResult<PagedResult<RankedPattern>>> Patterns(
        Guid id, [FromQuery] CorrelationQuery query, CancellationToken token)
    {
        var result = await correlation.GetAsync(id, query, token);
        return result == null ? NotFound() : Ok(result.Patterns);
    }

    [HttpGet("correlation")]
    public async Task<ActionResult<IncidentEvidenceDto>> Evidence(
        Guid id, [FromQuery] CorrelationQuery query, CancellationToken token)
    {
        var result = await correlation.GetAsync(id, query, token);
        return result == null ? NotFound() : Ok(result);
    }
}
