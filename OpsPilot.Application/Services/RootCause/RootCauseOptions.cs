namespace OpsPilot.Application.Services.RootCause;

public sealed class RootCauseOptions
{
    public ScoreWeights Weights { get; init; } = new();
    public bool Automatic { get; init; } = true;
    public int CooldownMinutes { get; init; } = 10;
    public int BatchSize { get; init; } = 5;
    public int PollSeconds { get; init; } = 60;

    public void Validate()
    {
        Weights.Validate();
        if (CooldownMinutes is < 1 or > 1440 || BatchSize is < 1 or > 25 || PollSeconds is < 10 or > 3600)
            throw new ArgumentException("Invalid root cause scheduling limits.");
    }
}

public sealed record ScoreWeights
{
    public decimal Timing { get; init; } = 25;
    public decimal Dependency { get; init; } = 25;
    public decimal Severity { get; init; } = 20;
    public decimal Anomaly { get; init; } = 15;
    public decimal Health { get; init; } = 10;
    public decimal Correlation { get; init; } = 5;

    public void Validate()
    {
        decimal[] values = [Timing, Dependency, Severity, Anomaly, Health, Correlation];
        if (values.Any(x => x is < 0 or > 100) || values.Sum() != 100)
            throw new ArgumentException("Root cause weights must be nonnegative percentages totaling 100.");
    }
}
