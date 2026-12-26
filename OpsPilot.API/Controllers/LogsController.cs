
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using OpsPilot.API.Security;
using OpsPilot.Application.DTOs.Logs;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class LogsController : ControllerBase
{
    private readonly ILogManager _logManager;

    public LogsController(ILogManager logManager)
    {
        _logManager = logManager;
    }

    private bool MayWrite(Guid serviceId) =>
        User.Identity?.AuthenticationType != ServiceKeyHandler.SchemeName ||
        User.HasClaim("service_id", serviceId.ToString());

    [Authorize(Policy = Policies.Ingest)]
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateLogDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!MayWrite(request.ServiceId)) return Forbid();
            var log = await _logManager.CreateAsync(
                request,
                cancellationToken);

            return CreatedAtAction(
                nameof(GetById),
                new { id = log.Id },
                log);
        }
        catch (LogValidationException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }

    [Authorize(Policy = Policies.Ingest)]
    [HttpPost("batch")]
    [RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> CreateBatch(
        [FromBody] BatchLogDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            if (request.Logs.Any(log => log == null)) return BadRequest();
            if (request.Logs.Any(log => !MayWrite(log.ServiceId))) return Forbid();
            var count = await _logManager.CreateBatchAsync(
                request,
                cancellationToken);

            return StatusCode(
                StatusCodes.Status201Created,
                new
                {
                    message = "Logs ingested successfully.",
                    ingestedCount = count
                });
        }
        catch (LogValidationException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }

    // GET: api/logs
    [Authorize(Policy = Policies.Operate)]
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] LogFilterDto filter,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _logManager.GetAllAsync(
                filter,
                cancellationToken);

            return Ok(result);
        }
        catch (LogValidationException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }

    // Normalization retains arbitrary message text. Keep it behind the raw-log policy.
    [Authorize(Policy = Policies.Operate)]
    [HttpGet("{id:guid}/template")]
    public async Task<IActionResult> Template(Guid id, CancellationToken token)
    {
        var log = await _logManager.GetByIdAsync(id, token);
        return log == null ? NotFound() : Ok(new { message = Application.Utilities.LogNormalizer.Normalize(log.Message) });
    }

    // GET: api/logs/{id}
    [Authorize(Policy = Policies.Operate)]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var log = await _logManager.GetByIdAsync(
            id,
            cancellationToken);

        if (log is null)
        {
            return NotFound(new
            {
                message = "Application log not found."
            });
        }

        return Ok(log);
    }

    // GET: api/logs/correlation/{correlationId}
    [Authorize(Policy = Policies.Operate)]
    [HttpGet("correlation/{correlationId}")]
    public async Task<IActionResult> GetByCorrelationId(
        string correlationId,
        CancellationToken cancellationToken,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 100)
    {
        try
        {
            var result =
                await _logManager.GetByCorrelationIdAsync(
                    correlationId,
                    pageNumber,
                    pageSize,
                    cancellationToken);

            return Ok(result);
        }
        catch (LogValidationException ex)
        {
            return BadRequest(new
            {
                message = ex.Message
            });
        }
    }

    // GET: api/logs/statistics
    [Authorize(Policy = Policies.Read)]
    [HttpGet("statistics")]
    public async Task<IActionResult> GetStatistics(
        CancellationToken cancellationToken)
    {
        var statistics =
            await _logManager.GetStatisticsAsync(
                cancellationToken);

        return Ok(statistics);
    }
}
