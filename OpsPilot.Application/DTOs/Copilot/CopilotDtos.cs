using System.ComponentModel.DataAnnotations;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Copilot;

public enum CopilotTask { Question, Summary, RootCause, Troubleshooting, Postmortem, Handover }
public enum EvidenceKind { Incident, Timeline, Health, ErrorLog, Pattern, Anomaly, Dependency,
    BlastRadius, RootCause, CounterEvidence, Recovery, Mitigation, Change }
public enum ClaimType { Observed, Inferred, Suspected, Unknown }
public enum Topic { Overview, Cause, Impact, Symptoms, Timeline, Recovery, Investigation, Evidence, Unknown }

public sealed record StartConversation(Guid IncidentId);
public sealed record AskCopilot([Required, StringLength(1000, MinimumLength = 2)] string Question);
public sealed record ConversationDto(Guid Id, Guid IncidentId, DateTime CreatedAt, int TurnCount);
public sealed record TurnDto(Guid Id, Guid ConversationId, Guid IncidentId, int Sequence,
    string Question, DateTime CreatedAt, CopilotResponse Response);

public sealed record EvidenceRef(string Key, Guid IncidentId, EvidenceKind Kind, ClaimType Classification,
    string SourceId, DateTime At, Guid ServiceId, string? ServiceName, string Detail);
public sealed record ShiftIncident(Guid IncidentId, IncidentSeverity Severity, IncidentStatus Status,
    string? AssignedTeam, string[] EvidenceKeys, string OutstandingIssue, string NextAction);
public sealed record PostmortemDraft(string ExecutiveSummary, string Impact, string[] Timeline,
    string[] Symptoms, string CauseAssessment, string[] RecordedMitigations, string Recovery,
    string[] PreventiveRecommendations, string[] OutstandingItems, string[] EvidenceKeys)
{
    public bool RequiresHumanReview => true;
    public string Status => "Draft";
}
public sealed record TokenUsage(int Input, int Output);
public sealed record GenerationMetadata(string Provider, string Model, string PromptVersion,
    DateTime GeneratedAt, long DurationMs, int RetryCount, TokenUsage? Tokens, bool ContextTruncated);
public sealed record CopilotResponse(string Answer, string[] ObservedFacts, string[] Inferences,
    string[] SuspectedCauses, EvidenceRef[] SupportingEvidence, string[] InvestigationSteps,
    string[] MissingInformation, string[] Limitations, GenerationMetadata Generation,
    PostmortemDraft? Postmortem, ShiftIncident[]? Handover);
