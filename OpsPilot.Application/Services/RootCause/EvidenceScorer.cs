using OpsPilot.Application.DTOs.RootCause;

namespace OpsPilot.Application.Services.RootCause;

public record Signals(decimal? Timing, decimal? Dependency, decimal? Severity, decimal? Anomaly,
    decimal? Health, decimal? Correlation);

public static class EvidenceScorer
{
    public static EvidenceScore Calculate(Signals signals, ScoreWeights weights)
    {
        weights.Validate();
        ScoreFactor Factor(string name, decimal? value, decimal weight, string reason)
        {
            if (value is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(signals));
            return new(name, value, weight, value.GetValueOrDefault() * weight,
                value == null ? "Insufficient observations for this factor." : reason);
        }

        ScoreFactor[] factors =
        [
            Factor("Timing", signals.Timing, weights.Timing, signals.Timing switch
            {
                1 => "Failure preceded the reference time.",
                0.5m => "Failure coincided with the reference time.",
                _ => "Failure followed the reference time."
            }),
            Factor("Dependency", signals.Dependency, weights.Dependency, signals.Dependency switch
            {
                1 => "Shared upstream of multiple observed failures.",
                > 0 => "Upstream of the incident service.",
                _ => "No upstream support in the observed topology."
            }),
            Factor("Severity", signals.Severity, weights.Severity, "Highest observed error severity, regardless of repetition."),
            Factor("Anomaly", signals.Anomaly, weights.Anomaly, "Excess error volume above the historical baseline."),
            Factor("Health", signals.Health, weights.Health, "Fraction of failed probes, counting degraded successes at half weight."),
            Factor("Correlation", signals.Correlation, weights.Correlation, "Independent shared request ID support only.")
        ];
        return new(Math.Round(factors.Sum(x => x.Contribution), 2),
            factors.Where(x => x.Value.HasValue).Sum(x => x.Weight), factors);
    }
}
