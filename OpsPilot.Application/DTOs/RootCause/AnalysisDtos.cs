using System.ComponentModel.DataAnnotations;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.RootCause;

public sealed class AnalysisRequest
{
    [Range(1, 120)] public int BeforeMinutes { get; init; } = 15;
    [Range(1, 120)] public int AfterMinutes { get; init; } = 5;
    public DateTimeOffset? EvidenceCutoff { get; init; }
}

public record ServiceFact(Guid Id, string Name, string Environment, ServiceStatus? Status,
    DateTime? StatusAt);
public record EdgeFact(Guid Id, Guid ServiceId, Guid DependsOnServiceId, DateTime CreatedAt);
public record ProbeFact(Guid Id, Guid ServiceId, DateTime At, ServiceStatus Status, bool Successful);
public record TimelineFact(Guid Id, DateTime At, string EventType);
public record LogFact(Guid Id, Guid ServiceId, DateTime At, LogLevel Level, string? PatternId,
    Guid? AnchorLogId = null, bool UnknownComponent = false, bool HasCorrelationId = false);

public record AnalysisEvidence(Guid IncidentId, Guid PrimaryId, DateTime DetectedAt, DateTime From,
    DateTime Through, ServiceFact[] Services, EdgeFact[] Edges, ProbeFact[] Checks,
    TimelineFact[] Timeline, LogFact[] Logs);

public record ScoreFactor(string Factor, decimal? Value, decimal Weight, decimal Contribution, string Explanation);
public record EvidenceScore(decimal Total, decimal CoveragePercent, ScoreFactor[] Factors);
public record Failure(Guid ServiceId, DateTime At, Guid? HealthCheckId, ServiceStatus Status);
public record PotentialImpact(Guid ServiceId, int Depth, Guid[] ShortestPath, bool ObservedFailure, bool PossibleCascade);
public record PatternSupport(string PatternId, int Occurrences, Guid[] LogIds);

public record CauseCandidate(ServiceFact Service, ServiceRelation? Relation, Failure? FirstFailure,
    EvidenceScore Score, bool CommonDependency, int DirectImpact, int IndirectImpact,
    PotentialImpact[] Impact, PatternSupport[] Patterns, AnomalyAssessment Anomaly,
    long?[] Baseline, RankedLog[] CorrelatedLogs, string[] Contradictions, string[] MissingEvidence,
    string Explanation);

public record UnverifiedHypothesis(Guid LogId, DateTime At, string Explanation);
public record AnalysisFindings(bool Inconclusive, Guid? SuspectedServiceId, string Summary,
    CauseCandidate[] Candidates, Failure[] ObservedFailures, UnverifiedHypothesis[] UnverifiedHypotheses,
    string[] InvestigationSteps, string[] Limitations);

public record AnalysisResult(Guid AnalysisId, Guid IncidentId, DateTime AnalyzedAt, DateTime EvidenceCutoff,
    string Method, string AlgorithmVersion, AnalysisEvidence Evidence, AnalysisFindings Findings)
{
    public decimal LeadingEvidenceScore => Findings.Candidates[0].Score.Total;
    public decimal EvidenceCoveragePercent => Findings.Candidates[0].Score.CoveragePercent;
}

public record AnalysisSummary(Guid AnalysisId, Guid IncidentId, DateTime AnalyzedAt, DateTime? EvidenceCutoff,
    string Method, Guid? SuspectedServiceId, decimal? EvidenceScore, string Summary);
