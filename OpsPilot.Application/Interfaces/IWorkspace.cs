using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.Interfaces;

public record ProbeSummary(Guid ServiceId, DateTime CheckedAt, long ResponseTimeMs, ServiceStatus Status, int? HttpStatusCode);
public record IntervalMetrics(DateTime From, double? ResponseMs, int Incidents, int Errors);
public record ActivitySeries(int IntervalMinutes, IntervalMetrics[] Points, Dictionary<IncidentSeverity, int> Severity);

public interface IWorkspace
{
    Task<List<ProbeSummary>> ChecksAsync(Guid? serviceId, CancellationToken token);
    Task<ActivitySeries> ActivityAsync(int hours, Guid? serviceId, CancellationToken token);
    Task<List<ConversationDto>> ConversationsAsync(Guid incidentId, int offset, int size, CancellationToken token);
}
