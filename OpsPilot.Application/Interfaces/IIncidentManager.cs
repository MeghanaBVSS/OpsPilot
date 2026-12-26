
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Incidents;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.Interfaces;

public interface IIncidentManager
{
    Task<PagedResult<IncidentDto>> GetAllAsync(
        IncidentFilterDto filter,
        CancellationToken cancellationToken = default);

    Task<IncidentDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<List<IncidentTimelineDto>> GetTimelineAsync(
        Guid incidentId,
        CancellationToken cancellationToken = default);

    Task<List<IncidentAlertDto>> GetAlertsAsync(
        Guid incidentId,
        CancellationToken cancellationToken = default);

    Task<IncidentStatisticsDto> GetStatisticsAsync(
        CancellationToken cancellationToken = default);

    Task<IncidentDto?> AcknowledgeAsync(
        Guid id,
        AcknowledgeIncidentDto request,
        CancellationToken cancellationToken = default);

    Task<IncidentDto?> AssignAsync(
        Guid id,
        AssignIncidentDto request,
        CancellationToken cancellationToken = default);

    Task<IncidentDto?> UpdateStatusAsync(
        Guid id,
        UpdateIncidentStatusDto request,
        CancellationToken cancellationToken = default);

    Task<IncidentDto?> ResolveAsync(
        Guid id,
        ResolveIncidentDto request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IncidentStatus>?>
        GetAllowedTransitionsAsync(
            Guid id,
            CancellationToken cancellationToken = default);
}
