using OpsPilot.Application.DTOs.Intelligence;

namespace OpsPilot.Application.Services;

public static class AnomalyDetector
{
    public static AnomalyAssessment Evaluate(long? recent, IReadOnlyList<long?> history,
        int minimumCount, double threshold)
    {
        var counts = history.OfType<long>().Select(x => (double)x).ToArray();
        if (recent == null || counts.Length < 3 || counts.Length * 2 < history.Count)
            return new(false, recent, null, null, null, counts.Length, recent == null
                ? "No recent telemetry. Error frequency is unknown."
                : "Insufficient history. At least three and at least half of the baseline windows need telemetry.");

        var mean = counts.Average();
        var deviation = Math.Sqrt(counts.Average(n => (n - mean) * (n - mean)));
        // A one-event noise floor stabilizes quiet or constant baselines.
        var score = Math.Max(0, (recent.Value - mean) / Math.Max(1, deviation));
        var spike = recent >= minimumCount && score >= threshold;
        var outcome = spike ? "Potential error spike, not a confirmed outage."
            : recent < minimumCount ? "Below minimum volume." : "Below spike threshold.";
        var explanation = FormattableString.Invariant(
            $"{outcome} Observed {recent}, expected {mean:F2}, deviation {deviation:F2}, score {score:F2} (scale floor 1, threshold {threshold}, minimum {minimumCount}).");
        return new(spike, recent, Math.Round(mean, 4), Math.Round(deviation, 4),
            Math.Round(score, 4), counts.Length, explanation);
    }
}
