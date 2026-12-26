using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.API.Security;
using OpsPilot.Application.Realtime;
using System.Net;

namespace OpsPilot.API.Controllers;

[ApiController, Route("api/simulation"), Authorize(Policy = Policies.Admin)]
public sealed class SimulationController(IWebHostEnvironment environment, IConfiguration configuration,
    IHttpClientFactory clients, IOperationsPublisher events, ILogger<SimulationController> logger) : ControllerBase
{
    private bool Enabled => environment.IsDevelopment() && configuration.GetValue<bool>("Demo:SimulatorEnabled")
        && HttpContext.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address)
        && !Request.Headers.ContainsKey("X-Forwarded-For") && !Request.Headers.ContainsKey("Forwarded");

    [HttpGet]
    public Task<IActionResult> Status(CancellationToken token) => Invoke(null, token);

    [HttpPost("{mode}")]
    public Task<IActionResult> Change(string mode, CancellationToken token) => Invoke(mode, token);

    private async Task<IActionResult> Invoke(string? mode, CancellationToken token)
    {
        if (!Enabled) return NotFound();
        if (mode is not (null or "healthy" or "slow" or "down" or "error")) return BadRequest();
        try
        {
            using var client = clients.CreateClient("LocalSimulator");
            using var response = mode == null ? await client.GetAsync("status", token)
                : await client.PostAsync(mode, null, token);
            if (response.IsSuccessStatusCode &&
                await response.Content.ReadFromJsonAsync<ModeResult>(token) is { Mode: "healthy" or "slow" or "down" or "error" } result)
            {
                if (mode != null)
                {
                    try { events.Publish([new(OperationType.SimulatorModeChanged, Status: result.Mode)]); }
                    catch (Exception) { logger.LogWarning("Simulator notification failed."); }
                }
                return Ok(result);
            }
        }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { }
        return Problem(statusCode: 503, title: "Local simulator unavailable.");
    }

    private record ModeResult(string Mode);
}
