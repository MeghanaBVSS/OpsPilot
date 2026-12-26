using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.Application.DTOs.Dependencies;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Read)]
[ApiController]
[Route("api/dependencies")]
public sealed class DependenciesController(IDependencyManager manager, IAuthorizationService authorization) : ControllerBase
{
    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<DependencyDto>> Create(CreateDependencyDto request, CancellationToken token)
    {
        var dependency = await manager.CreateAsync(request, token);
        if (dependency is null) return NotFound(new { message = "One or both services were not found." });
        return CreatedAtAction(nameof(GetById), new { id = dependency.Id }, dependency);
    }

    [Authorize(Policy = Policies.Operate)]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DependencyDto>>> GetAll(CancellationToken token)
        => Ok(await manager.GetAllAsync(token));

    [Authorize(Policy = Policies.Operate)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DependencyDto>> GetById(Guid id, CancellationToken token)
    {
        var edge = await manager.GetByIdAsync(id, token);
        return edge is null ? NotFound() : Ok(edge);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token)
        => await manager.DeleteAsync(id, token) ? NoContent() : NotFound();

    [HttpGet("graph")]
    public async Task<ActionResult<DependencyGraphDto>> GetGraph(CancellationToken token)
    {
        var graph = await manager.GetGraphAsync(token);
        if (!(await authorization.AuthorizeAsync(User, Policies.Operate)).Succeeded)
            graph = graph with { Edges = graph.Edges.Select(edge => edge with { Description = null }).ToList() };
        return Ok(graph);
    }

    [HttpGet("services/{serviceId:guid}/chains")]
    public async Task<ActionResult<IReadOnlyList<DependencyStepDto>>> GetChains(
        Guid serviceId, CancellationToken token)
    {
        var steps = await manager.GetChainsAsync(serviceId, token);
        return steps is null ? NotFound() : Ok(steps);
    }

    [HttpGet("services/{serviceId:guid}/blast-radius")]
    public async Task<ActionResult<BlastRadiusDto>> GetBlastRadius(Guid serviceId, CancellationToken token)
    {
        var result = await manager.GetBlastRadiusAsync(serviceId, token);
        return result is null ? NotFound() : Ok(result);
    }
}
