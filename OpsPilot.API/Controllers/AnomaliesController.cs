using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Operate)]
[ApiController]
[Route("api/anomalies")]
public sealed class AnomaliesController(IAnomalyManager manager) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<AnomalyDto>> List([FromQuery] AnomalyQuery query, CancellationToken token)
        => manager.AnalyzeAsync(query, token);

    [HttpGet("{serviceId:guid}")]
    public async Task<ActionResult<AnomalyDto>> Details(
        Guid serviceId, [FromQuery] AnomalyQuery query, CancellationToken token)
    {
        query.ServiceId = serviceId;
        query.IncludeNormal = true;
        query.PageNumber = 1;
        var page = await manager.AnalyzeAsync(query, token);
        return page.Items.Count == 0 ? NotFound() : Ok(page.Items[0]);
    }
}
