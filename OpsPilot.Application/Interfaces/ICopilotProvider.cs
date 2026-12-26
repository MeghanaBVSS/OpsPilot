using OpsPilot.Application.DTOs.Copilot;

namespace OpsPilot.Application.Interfaces;

public record CopilotPrompt(string Version, string SystemInstructions, string UserData);
public record ProviderReply(string Json, TokenUsage? Usage = null, int Retries = 0);
public enum CopilotFailure { NotConfigured, Unavailable, Timeout, RateLimited, InvalidOutput }
public sealed class CopilotException(CopilotFailure failure, int retries = 0) : Exception("Copilot request failed.")
{
    public CopilotFailure Failure { get; } = failure;
    public int Retries { get; } = retries;
}

public interface ICopilotProvider
{
    string Name { get; }
    string Model { get; }
    Task<ProviderReply> GenerateAsync(CopilotPrompt prompt, CancellationToken token);
}
