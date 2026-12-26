using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.API.Security;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Security;

namespace OpsPilot.API.Controllers;

[ApiController, Route("api/services/{serviceId:guid}/keys"), Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ServiceKeysController(IServiceKeys keys) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid serviceId, [FromQuery] PageQuery page, CancellationToken token)
        => Ok(await keys.ListAsync(serviceId, page.Offset(), page.PageSize, token));

    [HttpPost]
    public Task<IActionResult> Create(Guid serviceId, KeyRequest request, CancellationToken token)
        => Issue(serviceId, null, request, token);

    [HttpPost("{id:guid}/rotate")]
    public Task<IActionResult> Rotate(Guid serviceId, Guid id, KeyRequest request, CancellationToken token)
        => Issue(serviceId, id, request, token);

    private async Task<IActionResult> Issue(Guid serviceId, Guid? id, KeyRequest request, CancellationToken token)
    {
        if (await keys.IssueAsync(serviceId, id, request, token) is not { } issued) return NotFound();
        HttpContext.Items["AuditResource"] = issued.Info.Id;
        return StatusCode(201, new { key = issued.Info, apiKey = issued.Secret });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid serviceId, Guid id, CancellationToken token)
        => await keys.RevokeAsync(serviceId, id, token) ? NoContent() : NotFound();
}
