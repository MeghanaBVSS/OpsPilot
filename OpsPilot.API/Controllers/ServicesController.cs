using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;

using Microsoft.AspNetCore.Mvc;
using OpsPilot.Application.DTOs.MonitoredServices;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Read)]
[ApiController]
[Route("api/services")]
public class ServicesController : ControllerBase
{
    private readonly IMonitoredServiceManager _manager;

    public ServicesController(
        IMonitoredServiceManager manager, IAuthorizationService authorization)
    {
        _manager = manager;
        _authorization = authorization;
    }

    private readonly IAuthorizationService _authorization;

    private static void Summarize(MonitoredServiceDto service)
    {
        service.Description = null;
        service.HealthCheckUrl = null;
        service.OwnerTeam = null;
    }

    [HttpGet]
    public async Task<ActionResult<
        IReadOnlyList<MonitoredServiceDto>>> GetAll(
        CancellationToken cancellationToken)
    {
        var services = await _manager
            .GetAllAsync(cancellationToken);

        if (!(await _authorization.AuthorizeAsync(User, Policies.Operate)).Succeeded)
            foreach (var item in services) Summarize(item);
        return Ok(services);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MonitoredServiceDto>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var service = await _manager
            .GetByIdAsync(id, cancellationToken);

        if (service is null)
            return NotFound();

        if (!(await _authorization.AuthorizeAsync(User, Policies.Operate)).Succeeded) Summarize(service);
        return Ok(service);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<MonitoredServiceDto>> Create(
        [FromBody] CreateMonitoredServiceDto dto,
        CancellationToken cancellationToken)
    {
        var service = await _manager
            .CreateAsync(dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { id = service.Id },
            service);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<MonitoredServiceDto>> Update(
        Guid id,
        [FromBody] UpdateMonitoredServiceDto dto,
        CancellationToken cancellationToken)
    {
        var service = await _manager
            .UpdateAsync(id, dto, cancellationToken);

        if (service is null)
            return NotFound();

        return Ok(service);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPatch("{id:guid}/toggle")]
    public async Task<ActionResult<MonitoredServiceDto>> Toggle(
        Guid id,
        CancellationToken cancellationToken)
    {
        var service = await _manager
            .ToggleAsync(id, cancellationToken);

        if (service is null)
            return NotFound();

        return Ok(service);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken)
    {
        var deleted = await _manager
            .DeleteAsync(id, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }
}
