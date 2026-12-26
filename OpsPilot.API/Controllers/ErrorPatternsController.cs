using OpsPilot.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.API.Controllers;

[Authorize(Policy = Policies.Operate)]
[ApiController]
[Route("api/error-patterns")]
public sealed class ErrorPatternsController(IErrorAnalytics analytics) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<ErrorPatternDto>> List([FromQuery] PatternQuery query, CancellationToken token)
        => analytics.PatternsAsync(query, null, token);

    [HttpGet("top")]
    public Task<PagedResult<ErrorPatternDto>> Top([FromQuery] PatternQuery query, CancellationToken token)
    {
        query.MinOccurrences = Math.Max(2, query.MinOccurrences);
        query.SortBy = PatternOrder.Occurrences;
        query.SortDescending = true;
        return analytics.PatternsAsync(query, null, token);
    }

    [HttpGet("trends")]
    public Task<PagedResult<ErrorTrendDto>> Trends([FromQuery] TrendQuery query, CancellationToken token)
        => analytics.TrendsAsync(query, token);

    [HttpGet("{patternId}")]
    public async Task<ActionResult<ErrorPatternDto>> Details(
        string patternId, [FromQuery] PatternQuery query, CancellationToken token)
    {
        query.PageNumber = 1;
        var page = await analytics.PatternsAsync(query, patternId, token);
        return page.Items.Count == 0 ? NotFound() : Ok(page.Items[0]);
    }
}
