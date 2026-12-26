namespace OpsPilot.Application.Services.Copilot;

public sealed class CopilotOptions
{
    public bool Enabled { get; init; } = true;
    public string Provider { get; init; } = "Mock";
    public bool AllowExternalRequests { get; init; }
    public string? Endpoint { get; init; }
    public string? Model { get; init; }
    public int TimeoutSeconds { get; init; } = 15;
    public int MaxRetries { get; init; } = 1;
    public double Temperature { get; init; } = 0;
    public int MaxCompletionTokens { get; init; } = 512;
    public int MaxContextBytes { get; init; } = 12000;
    public int MaxResponseBytes { get; init; } = 8192;
    public int HistoryTurns { get; init; } = 4;

    public void Validate()
    {
        if (TimeoutSeconds is < 1 or > 60 || MaxRetries is < 0 or > 2 ||
            !double.IsFinite(Temperature) || Temperature is < 0 or > 2 ||
            MaxCompletionTokens is < 64 or > 2048 || MaxContextBytes is < 1024 or > 48000 ||
            MaxResponseBytes is < 512 or > 32768 || HistoryTurns is < 0 or > 8)
            throw new ArgumentException("Invalid Copilot generation or context limits.");
    }
}
