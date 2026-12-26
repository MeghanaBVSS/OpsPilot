
using OpsPilot.Domain.Common;

namespace OpsPilot.Domain.Entities;

public class RootCauseAnalysis : BaseEntity
{
    public Guid IncidentId { get; set; }

    public Guid? SuspectedServiceId { get; set; }

    public string AnalysisMethod { get; set; }
        = "GraphBased";

    public string Summary { get; set; } = string.Empty;

    public string? EvidenceJson { get; set; }

    public DateTime? EvidenceCutoff { get; set; }

    public string? AnalysisKey { get; set; }

    public string? RecommendedActions { get; set; }

    public decimal? ConfidenceScore { get; set; }

    public int ImpactedServiceCount { get; set; }

    public bool IsAiGenerated { get; set; }

    public bool IsVerified { get; set; }

    public DateTime AnalyzedAt { get; set; }
        = DateTime.UtcNow;

    public Incident Incident { get; set; } = null!;

    public MonitoredService? SuspectedService { get; set; }
}
