using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.Interfaces;

namespace OpsPilot.Application.Services.Copilot;

public static class BriefingRenderer
{
    private sealed record Draft(string[] Citations, string[] Actions, bool Insufficient);
    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 5
    };

    private static readonly Dictionary<string, string> Checks = new()
    {
        ["health"] = "Compare failed probes with the last successful check and the recovery timestamp.",
        ["traces"] = "Inspect the referenced log IDs and compare request traces across services.",
        ["timeline"] = "Compare recorded lifecycle events with deployment and configuration change times.",
        ["dependencies"] = "Verify the dependency paths and check whether fallback routes were healthy.",
        ["baseline"] = "Compare the error sample with historical traffic and check for missing intervals."
    };

    private static Draft Parse(string json, EvidenceRef[] evidence, int maxBytes)
    {
        static CopilotException Invalid() => new(CopilotFailure.InvalidOutput);
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > maxBytes) throw Invalid();
        Draft? draft;
        try { draft = JsonSerializer.Deserialize<Draft>(json, Strict); }
        catch (JsonException) { throw Invalid(); }

        if (draft?.Citations is not { Length: <= 12 } citations ||
            draft.Actions is not { Length: >= 1 and <= 3 } actions ||
            (citations.Length == 0 && evidence.Length > 0) ||
            citations.Distinct().Count() != citations.Length || actions.Distinct().Count() != actions.Length ||
            citations.Any(key => key == null || !evidence.Any(e => e.Key == key)) ||
            actions.Any(key => key == null || !Checks.ContainsKey(key))) throw Invalid();
        return draft;
    }

    private static string Cite(EvidenceRef fact) =>
        $"[{fact.Key}] {fact.ServiceName ?? "Service"} · {fact.At:yyyy-MM-dd HH:mm:ss} UTC · {fact.Detail}";

    public static CopilotResponse Render(PreparedPrompt input, string json, GenerationMetadata metadata, int maxBytes)
    {
        var available = input.Context.Evidence;
        var draft = Parse(json, available, maxBytes);
        var ordered = draft.Citations.Select(key => available.Single(e => e.Key == key)).ToList();
        // A model cannot omit material counterevidence or the source of a document section.
        foreach (var fact in available)
            if (input.Task is CopilotTask.Postmortem or CopilotTask.Handover ||
                fact.Kind is EvidenceKind.Incident or EvidenceKind.RootCause or EvidenceKind.CounterEvidence or EvidenceKind.Recovery)
                if (!ordered.Contains(fact)) ordered.Add(fact);

        var steps = draft.Actions.Select(a => Checks[a]).ToArray();
        var missing = new List<string>();
        var limits = new List<string> { "Correlation and potential impact do not establish causation or customer impact." };
        if (input.Context.Truncated) limits.Add("Only a bounded selection of records is shown.");
        if (ordered.Any(e => e.Kind == EvidenceKind.CounterEvidence))
            limits.Add("Counterevidence exists. Verify the suspected cause before attribution.");
        var suspects = ordered.Where(e => e.Classification == ClaimType.Suspected).Select(Cite).ToArray();
        bool handover = input.Task == CopilotTask.Handover;
        if (!handover && suspects.Length == 0) missing.Add("No supported RCA suspect is available.");
        if (!handover && !available.Any(e => e.Kind is EvidenceKind.Health or EvidenceKind.ErrorLog))
            missing.Add("No probe or error sample is available.");
        if (input.Topic == Topic.Unknown) missing.Add("Ask about the incident, errors, timing, recovery, impact or investigation.");
        if (draft.Insufficient) missing.Add("The provider flagged insufficient or conflicting evidence.");

        var insufficient = draft.Insufficient || input.Topic == Topic.Unknown ||
            (input.Topic == Topic.Cause && suspects.Length == 0) ||
            (input.Topic == Topic.Recovery && !available.Any(e => e.Kind is EvidenceKind.Recovery or EvidenceKind.Mitigation)) ||
            (input.Topic == Topic.Symptoms && !available.Any(e => e.Kind is EvidenceKind.Health or EvidenceKind.ErrorLog));
        var lead = string.Join(" ", ordered.Take(3).Select(Cite));
        var answer = handover && available.Length == 0 ? "No active incidents were returned."
            : (insufficient ? "Insufficient evidence for a definitive answer. " : "") + lead;
        if (input.Task == CopilotTask.Troubleshooting) answer += " Next check: " + steps[0];
        if (input.Task == CopilotTask.Postmortem) answer = "Draft for human review. " + answer;

        PostmortemDraft? postmortem = null;
        if (input.Task == CopilotTask.Postmortem)
        {
            var chronology = ordered.OrderBy(f => f.At).ToArray();
            var mitigations = chronology.Where(f => f.Kind == EvidenceKind.Mitigation).Select(Cite).ToArray();
            if (mitigations.Length == 0) missing.Add("No recorded mitigation in the supplied evidence.");
            var recovery = chronology.LastOrDefault(f => f.Kind == EvidenceKind.Recovery);
            if (recovery == null) missing.Add("Recovery has not been established.");
            missing.Add("Verify business impact and customer impact with the incident owner.");
            postmortem = new(answer,
                (ordered.FirstOrDefault(f => f.Kind == EvidenceKind.BlastRadius) is { } radius ? Cite(radius) + " " : "") +
                    "Business impact, customer counts and financial loss are unknown.",
                chronology.Where(f => f.Kind is EvidenceKind.Timeline or EvidenceKind.Incident or EvidenceKind.Recovery or EvidenceKind.Mitigation)
                    .Select(Cite).ToArray(),
                chronology.Where(f => f.Kind is EvidenceKind.Health or EvidenceKind.ErrorLog or EvidenceKind.Pattern).Select(Cite).ToArray(),
                suspects.FirstOrDefault() ?? "Cause unconfirmed. Further evidence is required.",
                mitigations, recovery == null ? "Unknown." : Cite(recovery),
                ["Review alert coverage and dependency fallback tests with the owning team."],
                missing.ToArray(), ordered.Select(f => f.Key).ToArray());
        }
        var included = ordered.Select(f => f.Key).ToHashSet();
        var shift = input.Context.Shift?.Where(s => ordered.Any(r => r.IncidentId == s.IncidentId && r.Kind == EvidenceKind.Incident))
            .Select(s => s with { EvidenceKeys = s.EvidenceKeys.Where(included.Contains).ToArray() }).ToArray();
        return new(answer,
            ordered.Where(e => e.Classification == ClaimType.Observed).Select(Cite).ToArray(),
            ordered.Where(e => e.Classification == ClaimType.Inferred).Select(Cite).ToArray(),
            suspects, ordered.ToArray(), steps, missing.ToArray(), limits.ToArray(), metadata, postmortem, shift);
    }
}
