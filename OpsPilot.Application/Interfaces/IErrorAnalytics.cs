using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;

namespace OpsPilot.Application.Interfaces;

public interface IErrorAnalytics
{
    Task<PagedResult<ErrorPatternDto>> PatternsAsync(PatternQuery query, string? patternId, CancellationToken token);
    Task<PagedResult<ErrorTrendDto>> TrendsAsync(TrendQuery query, CancellationToken token);
}
