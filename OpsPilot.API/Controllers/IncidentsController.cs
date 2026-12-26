using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using OpsPilot.Application.Exceptions;
using OpsPilot.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Incidents;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Read)]
[ApiController]
[Route("api/incidents")]
public class IncidentsController : ControllerBase
{
    private readonly IIncidentManager _incidentManager;

    public IncidentsController(
        IIncidentManager incidentManager, IAuthorizationService authorization)
    {
        _incidentManager = incidentManager;
        _authorization = authorization;
    }

    private readonly IAuthorizationService _authorization;
    private async Task<bool> Can(string policy) => (await _authorization.AuthorizeAsync(User, policy)).Succeeded;

    private static void Summarize(IncidentDto incident)
    {
        incident.Description = null;
        incident.AssignedTeam = null;
        incident.ResolutionNotes = null;
    }

    // GET: api/incidents
    [HttpGet]
    public async Task<ActionResult<PagedResult<IncidentDto>>>
        GetAll(
            [FromQuery] IncidentFilterDto filter,
            CancellationToken cancellationToken)
    {
        if (filter.FromDate.HasValue
            && filter.ToDate.HasValue
            && filter.FromDate > filter.ToDate)
        {
            return BadRequest(new
            {
                message = "FromDate cannot be after ToDate."
            });
        }

        var summaryOnly = !await Can(Policies.Operate);
        if (summaryOnly && (filter.Search != null || filter.AssignedTeam != null)) return Forbid();
        var result = await _incidentManager.GetAllAsync(
            filter,
            cancellationToken);

        if (summaryOnly) foreach (var item in result.Items) Summarize(item);
        return Ok(result);
    }

    // GET: api/incidents/{id}
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<IncidentDto>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var incident = await _incidentManager.GetByIdAsync(
            id,
            cancellationToken);

        if (incident is null)
        {
            return NotFound(new
            {
                message = "Incident not found."
            });
        }

        if (!await Can(Policies.Operate)) Summarize(incident);
        return Ok(incident);
    }

    // GET: api/incidents/{id}/timeline
    [Authorize(Policy = Policies.Operate)]
    [HttpGet("{id:guid}/timeline")]
    public async Task<ActionResult<List<IncidentTimelineDto>>>
        GetTimeline(
            Guid id,
            CancellationToken cancellationToken)
    {
        var incident = await _incidentManager.GetByIdAsync(
            id,
            cancellationToken);

        if (incident is null)
        {
            return NotFound(new
            {
                message = "Incident not found."
            });
        }

        var timeline = await _incidentManager.GetTimelineAsync(
            id,
            cancellationToken);

        return Ok(timeline);
    }

    // GET: api/incidents/{id}/alerts
    [Authorize(Policy = Policies.Operate)]
    [HttpGet("{id:guid}/alerts")]
    public async Task<ActionResult<List<IncidentAlertDto>>>
        GetAlerts(
            Guid id,
            CancellationToken cancellationToken)
    {
        var incident = await _incidentManager.GetByIdAsync(
            id,
            cancellationToken);

        if (incident is null)
        {
            return NotFound(new
            {
                message = "Incident not found."
            });
        }

        var alerts = await _incidentManager.GetAlertsAsync(
            id,
            cancellationToken);

        return Ok(alerts);
    }

    // GET: api/incidents/statistics
    [HttpGet("statistics")]
    public async Task<ActionResult<IncidentStatisticsDto>>
        GetStatistics(
            CancellationToken cancellationToken)
    {
        var statistics =
            await _incidentManager.GetStatisticsAsync(
                cancellationToken);

        return Ok(statistics);
    }

[Authorize(Policy = Policies.Operate)]
[HttpPatch("{id:guid}/acknowledge")]
public async Task<ActionResult<IncidentDto>> Acknowledge(
    Guid id,
    [FromBody] AcknowledgeIncidentDto request,
    CancellationToken cancellationToken)
{
    try
    {
        var incident =
            await _incidentManager.AcknowledgeAsync(
                id, request, cancellationToken);

        if (incident is null)
            return NotFound();

        return Ok(incident);
    }
    catch (IncidentConflictException ex)
    {
        return Conflict(new { message = ex.Message });
    }
}

[Authorize(Policy = Policies.Manage)]
[HttpPatch("{id:guid}/assign")]
public async Task<ActionResult<IncidentDto>> Assign(
    Guid id,
    [FromBody] AssignIncidentDto request,
    CancellationToken cancellationToken)
{
    try
    {
        var incident = await _incidentManager.AssignAsync(
            id, request, cancellationToken);

        if (incident is null)
            return NotFound();

        return Ok(incident);
    }
    catch (IncidentConflictException ex)
    {
        return Conflict(new { message = ex.Message });
    }
}

[Authorize(Policy = Policies.Operate)]
[HttpPatch("{id:guid}/status")]
public async Task<ActionResult<IncidentDto>> UpdateStatus(
    Guid id,
    [FromBody] UpdateIncidentStatusDto request,
    CancellationToken cancellationToken)
{
    try
    {
        if (request.Status == IncidentStatus.Closed && !await Can(Policies.Manage)) return Forbid();
        var incident =
            await _incidentManager.UpdateStatusAsync(
                id, request, cancellationToken);

        if (incident is null)
            return NotFound();

        return Ok(incident);
    }
    catch (IncidentConflictException ex)
    {
        return Conflict(new { message = ex.Message });
    }
}

[Authorize(Policy = Policies.Operate)]
[HttpPatch("{id:guid}/resolve")]
public async Task<ActionResult<IncidentDto>> Resolve(
    Guid id,
    [FromBody] ResolveIncidentDto request,
    CancellationToken cancellationToken)
{
    try
    {
        var incident = await _incidentManager.ResolveAsync(
            id, request, cancellationToken);

        if (incident is null)
            return NotFound();

        return Ok(incident);
    }
    catch (IncidentConflictException ex)
    {
        return Conflict(new { message = ex.Message });
    }
}

[Authorize(Policy = Policies.Operate)]
[HttpGet("{id:guid}/transitions")]
public async Task<IActionResult> GetAllowedTransitions(
    Guid id,
    CancellationToken cancellationToken)
{
    var transitions =
        await _incidentManager.GetAllowedTransitionsAsync(
            id, cancellationToken);

    if (transitions is null)
        return NotFound();

    var mayClose = await Can(Policies.Manage);
    return Ok(transitions.Where(status => mayClose || status != IncidentStatus.Closed).Select(status => new
    {
        value = (int)status,
        name = status.ToString()
    }));
}

}
