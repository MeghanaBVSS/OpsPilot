using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OpsPilot.Application.Security;

namespace OpsPilot.API.Security;

public sealed class ServiceKeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, IServiceKeys keys) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ServiceKey";
    public const string Header = "X-Api-Key";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var values)) return AuthenticateResult.NoResult();
        if (Request.Headers.ContainsKey("Authorization") || values.Count != 1 ||
            await keys.AuthenticateAsync(values.ToString(), Context.RequestAborted) is not { } key)
            return AuthenticateResult.Fail("Invalid service credentials.");

        var identity = new ClaimsIdentity([new Claim("service_id", key.ServiceId.ToString()),
            new Claim("key_id", key.Id.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
