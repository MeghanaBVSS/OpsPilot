using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OpsPilot.Application.Security;
using static OpsPilot.Tests.Security.SecurityFixture;

namespace OpsPilot.Tests.Security;

public sealed class SessionTests
{
    [Fact]
    public async Task CredentialEndpointsHaveASharedRequestLimit()
    {
        await using var f = new SecurityFixture();
        using var client = f.Client();
        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/auth/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/api/auth/login", null)).StatusCode);
    }

    [Fact]
    public async Task BootstrapIsIdempotentAndPasswordsAreValidatedAndHashed()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        Assert.Equal(4, await f.Db.Roles.CountAsync());
        Assert.True((await f.Db.Users.SingleAsync()).PasswordHash != f.Password);
        using var admin = await f.Operator();
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users")).StatusCode);
        var id = (await Json(await admin.GetAsync("/api/auth/me"))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/users/{id}",
            new { displayName = "Last", isActive = false, roles = new[] { Roles.Viewer } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users",
            new { email = "test@example.org", displayName = "Weak", roles = new[] { Roles.Viewer }, password = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users",
            new { email = "test@example.org", displayName = "Other", roles = new[] { "Other" }, f.Password })).StatusCode);
        Assert.Equal(1, await f.Db.Users.CountAsync());
    }

    [Fact]
    public async Task AnonymousCallsAndMissingCsrfAreDeniedAndLockoutIsEnforced()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var client = f.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/services")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/login",
            new { f.Email, f.Password })).StatusCode);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await f.Login(client, password: NewPassword())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Login(client)).StatusCode);
        Assert.True((await f.Db.Users.SingleAsync()).LockoutEnd > DateTimeOffset.UtcNow);
        Assert.True(await f.Db.SecurityAuditEvents.AnyAsync(a => a.Action == "Auth.LockedOut"));
    }

    [Fact]
    public async Task InvalidBearerTokensFailEvenWithAnActiveSession()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var client = await f.Operator();
        var handler = new JwtSecurityTokenHandler();
        var source = handler.ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        Assert.Equal(TimeSpan.FromMinutes(15), source.ValidTo - source.ValidFrom);
        Assert.DoesNotContain(source.Claims, c => c.Type is "email" or "name" or "password");
        var bytes = Convert.FromBase64String(f.Services.GetRequiredService<IConfiguration>()["Security:SigningKey"]!);
        string Sign(string issuer, string audience, DateTime expiry, byte[] key) =>
            handler.WriteToken(new JwtSecurityToken(issuer, audience,
                source.Claims.Where(c => c.Type is "sid" or "sub" or "role"), expires: expiry,
                signingCredentials: new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256)));
        var expires = DateTime.UtcNow.AddMinutes(2);
        var aud = source.Audiences.Single();
        foreach (var token in new[] { "invalid", Sign("other", aud, expires, bytes),
            Sign(source.Issuer, "other", expires, bytes), Sign(source.Issuer, aud, DateTime.UtcNow.AddMinutes(-1), bytes),
            Sign(source.Issuer, aud, expires, RandomNumberGenerator.GetBytes(32)) })
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        }
    }

    internal static async Task Rotation(SecurityFixture f)
    {
        using var client = f.Client();
        var response = await f.Login(client);
        response.EnsureSuccessStatusCode();
        var cookie = Cookie(response, "Refresh");
        var attributes = response.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-OpsPilot-Refresh="));
        Assert.True(new[] { "httponly", "secure", "samesite=strict", "path=/" }.All(
            x => attributes.Contains(x, StringComparison.OrdinalIgnoreCase)));
        var original = await Json(response);
        Assert.False(original.TryGetProperty("refreshToken", out _));
        var session = original.GetProperty("sessionId").GetGuid();
        var grant = await f.Db.RefreshGrants.AsNoTracking().SingleAsync(g => g.SessionId == session);
        var raw = cookie.Split('=')[1];
        Assert.True(grant.TokenHash == Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw))));
        using var attacker = f.Client();
        attacker.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.BadRequest, (await attacker.PostAsync("/api/auth/refresh", null)).StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var next = await client.PostAsync("/api/auth/refresh", null);
        next.EnsureSuccessStatusCode();
        Assert.True(cookie != Cookie(next, "Refresh"));
        using var bearer = f.Client();
        bearer.DefaultRequestHeaders.Authorization = new("Bearer", (await Json(next)).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await bearer.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/auth/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearer.GetAsync("/api/auth/me")).StatusCode);
        Assert.True(await f.Db.SecurityAuditEvents.AnyAsync(e => e.Action == "Auth.RefreshReuse" && e.ResourceId == session));
    }

    [Fact]
    public async Task CookieRotationReplayAndCsrf()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        await Rotation(f);
    }

    [Fact]
    public async Task ConcurrentRefreshHasOneWinnerAndRevokesOnlyThatFamily()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var independent = await f.Operator();
        using var client = f.Client();
        var response = await f.Login(client);
        var id = (await Json(response)).GetProperty("sessionId").GetGuid();
        client.DefaultRequestHeaders.Add("Cookie", Cookie(response, "Refresh"));
        var results = await Task.WhenAll(client.PostAsync("/api/auth/refresh", null),
            client.PostAsync("/api/auth/refresh", null));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Unauthorized);
        Assert.NotNull((await f.Db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == id)).RevokedAt);
        Assert.Equal(2, await f.Db.RefreshGrants.CountAsync(g => g.SessionId == id));
        Assert.Equal(HttpStatusCode.OK, (await independent.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task PasswordChangeAndLogoutInvalidateExistingSessions()
    {
        await using var f = new SecurityFixture();
        await f.SeedAsync();
        using var first = await f.Operator();
        using var second = await f.Operator();
        var newPassword = NewPassword();
        var change = await first.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = f.Password, newPassword });
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/auth/me")).StatusCode);
        using var client = f.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Login(client)).StatusCode);
        var token = await Json(await f.Login(client, password: newPassword));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
}
