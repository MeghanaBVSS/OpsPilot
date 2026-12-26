using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using OpsPilot.Application.Security;
using SessionOptions = OpsPilot.Application.Security.SessionOptions;

namespace OpsPilot.API.Security;

public sealed class AccessTokens
{
    private readonly SymmetricSecurityKey key;
    private readonly string issuer;
    private readonly string audience;
    private readonly TimeProvider clock;
    private readonly SessionOptions options;

    public AccessTokens(IConfiguration config, IHostEnvironment environment, TimeProvider clock, SessionOptions options)
    {
        this.clock = clock;
        this.options = options;
        issuer = config["Security:Issuer"] ?? "OpsPilot";
        audience = config["Security:Audience"] ?? "OpsPilot.API";
        var value = config["Security:SigningKey"];
        var bytes = new byte[128];
        if (value == null && environment.IsDevelopment())
            key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        else if (value != null && Convert.TryFromBase64String(value, bytes, out var length) && length >= 32)
            key = new SymmetricSecurityKey(bytes[..length]);
        else
            throw new InvalidOperationException("Set Security:SigningKey to 32–128 random bytes encoded as Base64.");
        if (options.AccessMinutes is < 1 or > 60 || options.RefreshDays is < 1 or > 90 ||
            string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
            throw new InvalidOperationException("Invalid token lifetimes, issuer or audience.");
    }

    public void Configure(JwtBearerOptions jwt)
    {
        jwt.MapInboundClaims = false;
        jwt.IncludeErrorDetails = false;
        jwt.SaveToken = false;
        jwt.TokenValidationParameters = new()
        {
            ValidateIssuer = true, ValidIssuer = issuer, ValidateAudience = true, ValidAudience = audience,
            IgnoreTrailingSlashWhenValidatingAudience = false, ValidateIssuerSigningKey = true,
            IssuerSigningKey = key, RequireSignedTokens = true, ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.Zero,
            NameClaimType = "sub", RoleClaimType = "role"
        };
        jwt.Events.OnMessageReceived = context =>
        {
            var request = context.Request;
            if (request.IsHttps && request.Path == Realtime.OperationsHub.Route &&
                context.HttpContext.WebSockets.IsWebSocketRequest &&
                !request.Headers.ContainsKey("Authorization") &&
                request.Query.TryGetValue("access_token", out var token) && token.Count == 1)
                context.Token = token[0];
            return Task.CompletedTask;
        };
        jwt.Events.OnTokenValidated = async context =>
        {
            var sessions = context.HttpContext.RequestServices.GetRequiredService<ISessions>();
            if (context.Principal?.FindFirstValue("sub") is not { } id ||
                !Guid.TryParse(context.Principal.FindFirstValue("sid"), out var session) ||
                !await sessions.IsValidAsync(id, session, context.HttpContext.RequestAborted))
                context.Fail("Inactive session.");
        };
    }

    public object Issue(IssuedSession session)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expiry = new[] { now.AddMinutes(options.AccessMinutes),
            DateTime.SpecifyKind(session.ExpiresAt, DateTimeKind.Utc) }.Min();
        var claims = new List<Claim> { new("sub", session.UserId), new("sid", session.Id.ToString()) };
        claims.AddRange(session.Roles.Select(role => new Claim("role", role)));
        var token = new JwtSecurityToken(issuer, audience, claims, now, expiry,
            new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new { accessToken = new JwtSecurityTokenHandler().WriteToken(token),
            tokenType = "Bearer", expiresAt = expiry, sessionId = session.Id };
    }
}
