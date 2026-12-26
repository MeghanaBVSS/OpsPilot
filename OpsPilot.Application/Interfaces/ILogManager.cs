
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Logs;

namespace OpsPilot.Application.Interfaces;

public interface ILogManager
{
    Task<ApplicationLogDto> CreateAsync(
        CreateLogDto request,
        CancellationToken cancellationToken = default);

    Task<int> CreateBatchAsync(
        BatchLogDto request,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ApplicationLogDto>> GetAllAsync(
        LogFilterDto filter,
        CancellationToken cancellationToken = default);

    Task<ApplicationLogDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ApplicationLogDto>>
        GetByCorrelationIdAsync(
            string correlationId,
            int pageNumber = 1,
            int pageSize = 100,
            CancellationToken cancellationToken = default);

    Task<LogStatisticsDto> GetStatisticsAsync(
        CancellationToken cancellationToken = default);
}
