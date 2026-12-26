using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.DTOs.RootCause;

namespace OpsPilot.Application.Interfaces;

public interface IRootCauseManager
{
    Task<(AnalysisResult Result, bool Created)?> AnalyzeAsync(Guid incidentId, AnalysisRequest request, CancellationToken token);
    Task<AnalysisResult?> GetAsync(Guid analysisId, CancellationToken token);
    Task<AnalysisResult?> LatestAsync(Guid incidentId, CancellationToken token);
    Task<PagedResult<AnalysisSummary>?> HistoryAsync(Guid incidentId, PageQuery page, CancellationToken token);
}
