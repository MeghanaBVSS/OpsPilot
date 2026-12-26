using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.Security;
using SessionOptions = OpsPilot.Application.Security.SessionOptions;

namespace OpsPilot.API.Security;

public static class Policies
{
    public const string Read = "ReadDashboard";
    public const string Operate = "InvestigateIncident";
    public const string Manage = "ManageIncident";
    public const string Admin = "Administer";
    public const string Ingest = "IngestLogs";
}

internal sealed class CurrentOperator(IHttpContextAccessor context) : ICurrentOperator
{
    private ClaimsPrincipal Principal => context.HttpContext!.User;
    public string Id => Principal.FindFirstValue("sub") ?? throw new InvalidOperationException("Operator required.");
    public bool IsAdministrator => Principal.IsInRole(Roles.Administrator);
}

public static class ApiSecurity
{
    public static void AddApiSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ISecurityAudit, SecurityAudit>();
        services.AddScoped<ICurrentOperator, CurrentOperator>();
        services.AddScoped<IAccounts, Accounts>();
        services.AddScoped<ISessions, Sessions>();
        services.AddSingleton(configuration.GetSection("Security").Get<SessionOptions>() ?? new());
        services.AddSingleton<AccessTokens>();
        services.AddIdentityCore<OperatorUser>(o =>
        {
            o.User.RequireUniqueEmail = true;
            o.Password.RequiredLength = 12;
            o.Password.RequiredUniqueChars = 5;
            o.Lockout.AllowedForNewUsers = true;
            o.Lockout.MaxFailedAccessAttempts = 5;
            o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddRoles<IdentityRole>().AddEntityFrameworkStores<OpsPilotDbContext>().AddSignInManager();
        services.AddHostedService<IdentityBootstrap>();
        services.AddScoped<IServiceKeys, ServiceKeys>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer()
            .AddScheme<AuthenticationSchemeOptions, ServiceKeyHandler>(ServiceKeyHandler.SchemeName, _ => { })
            .AddPolicyScheme("LogWriter", null, o => o.ForwardDefaultSelector = context =>
                context.Request.Headers.ContainsKey(ServiceKeyHandler.Header)
                    ? ServiceKeyHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme);
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<AccessTokens>((jwt, tokens) => tokens.Configure(jwt));
        services.AddAuthorization(o =>
        {
            o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                .RequireRole(Roles.Administrator).Build();
            o.AddPolicy(Policies.Read, p => p.RequireAuthenticatedUser().RequireRole(Roles.All));
            o.AddPolicy(Policies.Operate, p => p.RequireAuthenticatedUser()
                .RequireRole(Roles.Administrator, Roles.IncidentManager, Roles.Engineer));
            o.AddPolicy(Policies.Manage, p => p.RequireAuthenticatedUser()
                .RequireRole(Roles.Administrator, Roles.IncidentManager));
            o.AddPolicy(Policies.Admin, p => p.RequireAuthenticatedUser().RequireRole(Roles.Administrator));
            o.AddPolicy(Policies.Ingest, p => p.AddAuthenticationSchemes("LogWriter").RequireAuthenticatedUser()
                .RequireAssertion(c => c.User.Identity?.AuthenticationType == ServiceKeyHandler.SchemeName ||
                    c.User.IsInRole(Roles.Administrator)));
        });
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy("Credentials", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                }));
        });
        services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-Token";
            o.Cookie.Name = "__Host-OpsPilot-Csrf";
            o.Cookie.HttpOnly = true;
            o.Cookie.Path = "/";
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
        });
    }
}
