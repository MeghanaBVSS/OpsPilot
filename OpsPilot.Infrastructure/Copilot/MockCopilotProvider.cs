using System.Text.Json;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;

namespace OpsPilot.Infrastructure.Copilot;

public sealed class MockCopilotProvider : ICopilotProvider
{
    public string Name => "Mock";
    public string Model => "deterministic-v1";

    public Task<ProviderReply> GenerateAsync(CopilotPrompt prompt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var data = JsonSerializer.Deserialize<WireRequest>(prompt.UserData)!;
        var topic = data.Topic == "Evidence" ? data.PreviousTopics.LastOrDefault() ?? "Evidence" : data.Topic;
        string[] priority = topic switch
        {
            "Cause" => ["RootCause", "CounterEvidence", "Pattern", "Health", "Anomaly"],
            "Impact" => ["BlastRadius", "Dependency", "Health"],
            "Recovery" => ["Recovery", "Mitigation", "Timeline"],
            "Timeline" => ["Incident", "Timeline", "Recovery"],
            "Symptoms" => ["ErrorLog", "Pattern", "Anomaly", "Health"],
            "Investigation" => ["CounterEvidence", "RootCause", "Anomaly", "Pattern", "Health"],
            _ => ["Incident", "RootCause", "Health", "Pattern", "Change"]
        };
        var ordered = data.Evidence.OrderBy(e => Array.IndexOf(priority, e.Kind) is var p && p >= 0 ? p : 99);
        var keys = ordered.Take(8).Select(x => x.Key).ToArray();
        var insufficient = data.Topic == "Unknown" || !data.Evidence.Any(x => priority.Contains(x.Kind))
            || (topic == "Cause" && !data.Evidence.Any(x => x.Classification == "Suspected"))
            || data.Evidence.Any(x => x.Kind == "CounterEvidence");
        string[] actions = topic switch
        {
            "Impact" => ["dependencies", "health"],
            "Timeline" or "Recovery" => ["timeline", "health"],
            "Symptoms" => ["traces", "baseline"],
            _ => ["health", "traces", "dependencies"]
        };
        return Task.FromResult(new ProviderReply(JsonSerializer.Serialize(new { citations = keys, actions, insufficient })));
    }
}
