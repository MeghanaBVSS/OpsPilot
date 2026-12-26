using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.Controllers;
using OpsPilot.Application.Security;

namespace OpsPilot.API.Middleware;

public sealed class SecurityAuditMiddleware(RequestDelegate next, IServiceScopeFactory factory,
    TimeProvider clock, ILogger<SecurityAuditMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);
        var endpoint = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        var code = context.Response.StatusCode;
        if (endpoint == null || (code is not (401 or 403) &&
            endpoint.ControllerName is not ("Auth" or "Users" or "ServiceKeys" or "SecurityAudit") &&
            (HttpMethods.IsGet(context.Request.Method) || endpoint.ControllerName == "Logs"))) return;

        // Only server-defined action names, authenticated identifiers and typed route IDs are admitted.
        var action = context.Items["AuditAction"] as string ?? $"{endpoint.ControllerName}.{endpoint.ActionName}";
        var actor = context.Items["AuditActor"] as string ?? context.User.FindFirstValue("sub")
            ?? context.User.FindFirstValue("key_id");
        var resource = context.Items["AuditResource"] as Guid?;
        if (!resource.HasValue && Guid.TryParse(context.Request.RouteValues["id"]?.ToString(), out var id))
            resource = id;
        var entry = new AuditEntry(clock.GetUtcNow().UtcDateTime, action, actor, resource, code, context.TraceIdentifier);
        try
        {
            // Avoid accidentally saving changes tracked by an action that failed.
            await using var scope = factory.CreateAsyncScope();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await scope.ServiceProvider.GetRequiredService<ISecurityAudit>().WriteAsync(entry, timeout.Token);
        }
        catch (Exception)
        {
            logger.LogError("Security audit persistence failed for {Action} with status {StatusCode}, trace {TraceId}",
                action, code, context.TraceIdentifier);
        }
    }
}
