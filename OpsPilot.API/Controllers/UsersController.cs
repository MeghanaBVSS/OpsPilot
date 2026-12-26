using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.API.Security;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Security;

namespace OpsPilot.API.Controllers;

[ApiController, Route("api/users"), Authorize(Policy = Policies.Admin)]
public sealed class UsersController(IAccounts accounts) : ControllerBase
{
    [HttpGet("roles")]
    public IActionResult AvailableRoles() => Ok(Roles.All);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery page, CancellationToken token)
        => Ok(await accounts.ListAsync(page.Offset(), page.PageSize, token));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
        => await accounts.FindAsync(id.ToString()) is { } user ? Ok(user) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Create(CreateUser request, CancellationToken token)
    {
        var user = await accounts.CreateAsync(request, token);
        HttpContext.Items["AuditResource"] = Guid.Parse(user.Id);
        return CreatedAtAction(nameof(Get), new { user.Id }, user);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateUser request, CancellationToken token)
        => await accounts.UpdateAsync(id.ToString(), request, token) is { } result ? Ok(result) : NotFound();
}
