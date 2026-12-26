using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.API.Security;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;

namespace OpsPilot.API.Controllers;

[ApiController, Route("api/workspace"), Authorize(Policy = Policies.Read)]
public sealed class WorkspaceController(IWorkspace workspace, IWebHostEnvironment environment,
    IConfiguration configuration, CopilotOptions copilot) : ControllerBase
{
    [HttpGet]
    public IActionResult Info() => Ok(new
    {
        environment = environment.EnvironmentName,
        synthetic = Environment.GetEnvironmentVariable("OPSPILOT_CONTAINER") == "1" &&
            Environment.GetEnvironmentVariable("OPSPILOT_SMOKE") == "1",
        simulatorProbe = Environment.GetEnvironmentVariable("OPSPILOT_CONTAINER") == "1"
            ? "http://simulator:17001/health" : null,
        chaos = environment.IsDevelopment() && configuration.GetValue<bool>("Demo:SimulatorEnabled"),
        provider = OpsPilot.API.Middleware.LocalCopilotFilter.Available(Request, environment, copilot) ? copilot.Provider : null
    });

    [HttpGet("checks")]
    public Task<List<ProbeSummary>> Checks(Guid? serviceId, CancellationToken token) =>
        workspace.ChecksAsync(serviceId, token);

    [HttpGet("activity")]
    public Task<ActivitySeries> Activity(Guid? serviceId, CancellationToken token, [Range(1,168)] int hours = 24) =>
        workspace.ActivityAsync(hours, serviceId, token);
}
