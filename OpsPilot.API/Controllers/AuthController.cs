using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OpsPilot.API.Security;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Security;

namespace OpsPilot.API.Controllers;

[ApiController, Route("api/auth"), Authorize(Policy = Policies.Read)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController(UserManager<OperatorUser> users, SignInManager<OperatorUser> signIn,
    ISessions sessions, IAccounts accounts, AccessTokens tokens, IAntiforgery csrf) : ControllerBase
{
    private const string CookieName = "__Host-OpsPilot-Refresh";
    private string UserId => User.FindFirstValue("sub")!;
    private Guid SessionId => Guid.Parse(User.FindFirstValue("sid")!);
    private static CookieOptions Cookie(DateTime? expiry = null) => new()
    {
        Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/",
        Expires = expiry.HasValue ? DateTime.SpecifyKind(expiry.Value, DateTimeKind.Utc) : null
    };

    public sealed class LoginRequest
    {
        [Required, EmailAddress, MaxLength(256)] public required string Email { get; init; }
        [Required, MaxLength(256)] public required string Password { get; init; }
    }

    public sealed class PasswordRequest
    {
        [Required, MaxLength(256)] public required string CurrentPassword { get; init; }
        [Required, MaxLength(256)] public required string NewPassword { get; init; }
    }

    [AllowAnonymous, HttpGet("csrf")]
    public IActionResult Csrf() => Ok(new { token = csrf.GetAndStoreTokens(HttpContext).RequestToken });

    [EnableRateLimiting("Credentials")]
    [AllowAnonymous, HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken token)
    {
        if (!await csrf.IsRequestValidAsync(HttpContext)) return BadRequest();
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user == null || !user.IsActive ||
            !(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
        {
            if (user != null)
            {
                HttpContext.Items["AuditResource"] = Guid.Parse(user.Id);
                if (await users.IsLockedOutAsync(user)) HttpContext.Items["AuditAction"] = "Auth.LockedOut";
            }
            return Unauthorized();
        }
        return Issue(await sessions.StartAsync(user.Id, user.SecurityStamp!, token));
    }

    [EnableRateLimiting("Credentials")]
    [AllowAnonymous, HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken token)
    {
        if (!await csrf.IsRequestValidAsync(HttpContext)) return BadRequest();
        if (!Request.Cookies.TryGetValue(CookieName, out var raw)) return Unauthorized();
        var (session, replayedFamily) = await sessions.RotateAsync(raw, token);
        if (session != null) return Issue(session);
        if (replayedFamily.HasValue)
        {
            HttpContext.Items["AuditAction"] = "Auth.RefreshReuse";
            HttpContext.Items["AuditResource"] = replayedFamily.Value;
        }
        Response.Cookies.Delete(CookieName, Cookie());
        return Unauthorized();
    }

    private IActionResult Issue(IssuedSession session)
    {
        HttpContext.Items["AuditActor"] = session.UserId;
        HttpContext.Items["AuditResource"] = session.Id;
        Response.Cookies.Append(CookieName, session.RefreshToken, Cookie(session.ExpiresAt));
        return Ok(tokens.Issue(session));
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me() => Ok(await accounts.FindAsync(UserId));

    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions(CancellationToken token)
        => Ok(await sessions.ListAsync(UserId, token));

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken token)
    {
        HttpContext.Items["AuditResource"] = id;
        if (!await sessions.RevokeAsync(UserId, id, token)) return NotFound();
        if (id == SessionId) Response.Cookies.Delete(CookieName, Cookie());
        return NoContent();
    }

    [HttpPost("logout")]
    public Task<IActionResult> Logout(CancellationToken token) => Revoke(SessionId, token);

    [EnableRateLimiting("Credentials")]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(PasswordRequest request, CancellationToken token)
    {
        await accounts.ChangePasswordAsync(UserId, request.CurrentPassword, request.NewPassword, token);
        Response.Cookies.Delete(CookieName, Cookie());
        return NoContent();
    }
}
