using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.API.Security;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Security;

namespace OpsPilot.API.Controllers;

[ApiController, Route("api/security/audit"), Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SecurityAuditController(ISecurityAudit audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery page, CancellationToken token)
        => Ok(await audit.ListAsync(page.Offset(), page.PageSize, token));
}
