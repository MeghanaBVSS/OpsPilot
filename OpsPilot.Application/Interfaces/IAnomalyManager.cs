using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;

namespace OpsPilot.Application.Interfaces;

public interface IAnomalyManager
{
    Task<PagedResult<AnomalyDto>> AnalyzeAsync(AnomalyQuery query, CancellationToken token);
}
