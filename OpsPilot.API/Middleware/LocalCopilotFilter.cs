using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;

namespace OpsPilot.API.Middleware;

public sealed class LocalCopilotFilter(IWebHostEnvironment environment, CopilotOptions options)
    : IAsyncResourceFilter, IAsyncExceptionFilter
{
    private static bool Local(string name) => name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || IPAddress.TryParse(name, out var address) && IPAddress.IsLoopback(address);

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var headers = request.Headers;
        if (!environment.IsDevelopment() || !options.Enabled ||
            context.HttpContext.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
            !Local(request.Host.Host) || headers.ContainsKey("Forwarded") || headers.ContainsKey("X-Forwarded-For") ||
            headers.ContainsKey("X-Real-IP") || headers["Sec-Fetch-Site"] == "cross-site" ||
            (headers.ContainsKey("Origin") && (!Uri.TryCreate(headers.Origin, UriKind.Absolute, out var origin) || !Local(origin.Host))))
        {
            context.Result = new NotFoundResult();
            return;
        }
        await next();
    }

    public Task OnExceptionAsync(ExceptionContext context)
    {
        if (context.Exception is CopilotException exception)
        {
            var (status, title) = exception.Failure switch
            {
                CopilotFailure.RateLimited => (429, "Copilot rate limited. Retry later."),
                CopilotFailure.Timeout => (504, "Copilot timed out."),
                CopilotFailure.InvalidOutput => (502, "Copilot returned an invalid or ungrounded response."),
                CopilotFailure.NotConfigured => (503, "Copilot provider is not configured."),
                _ => (503, "Copilot provider is unavailable.")
            };
            context.Result = new ObjectResult(new ProblemDetails { Status = status, Title = title }) { StatusCode = status };
            context.ExceptionHandled = true;
        }
        return Task.CompletedTask;
    }
}
