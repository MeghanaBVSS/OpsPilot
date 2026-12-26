using System.ComponentModel.DataAnnotations;
using OpsPilot.Application.Common;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Intelligence;

public sealed class CorrelationQuery : PageQuery
{
    [Range(1, 1440)] public int BeforeMinutes { get; set; } = 15;
    [Range(1, 1440)] public int AfterMinutes { get; set; } = 15;
}

public enum ServiceRelation { IncidentService, Dependency, Dependent, SharedCorrelationOnly }

public record EvidenceService(Guid Id, string Name, string Environment);
public record EvidenceLog(Guid LogId, string PatternId, EvidenceService Service,
    DateTime LoggedAt, LogLevel Level, bool SharedCorrelationId);

public record RankedLog(EvidenceLog Observed, ServiceRelation Relation, int? DependencyDepth,
    int PatternFrequency, int RelevanceScore, string Explanation);

public record RankedPattern(string PatternId, EvidenceService Service, int Occurrences,
    DateTime FirstSeen, DateTime LastSeen, LogLevel Severity, int RelevanceScore,
    string Explanation, IReadOnlyList<Guid> SupportingLogIds);

public record IncidentEvidenceDto(Guid IncidentId, EvidenceService IncidentService, DateTime DetectedAt,
    DateTime From, DateTime To, PagedResult<RankedLog> Logs, PagedResult<RankedPattern> Patterns)
{
    public string Interpretation => "Observed errors ranked by proximity, frequency and context. Dependency impact is inferred. Correlation does not establish causation.";
}
