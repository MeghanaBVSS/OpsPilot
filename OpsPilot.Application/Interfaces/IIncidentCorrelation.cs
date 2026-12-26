using OpsPilot.Application.DTOs.Intelligence;

namespace OpsPilot.Application.Interfaces;

public interface IIncidentCorrelation
{
    Task<IncidentEvidenceDto?> GetAsync(Guid incidentId, CorrelationQuery query, CancellationToken token);
}
