using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.DTOs.Intelligence;

public sealed class AnomalyQuery : PageQuery
{
    public Guid? ServiceId { get; set; }
    public DateTimeOffset? ToDate { get; set; }
    [Range(1, 1440)] public int WindowMinutes { get; set; } = 15;
    [Range(3, 60)] public int BaselineWindows { get; set; } = 8;
    [Range(1, 1000000)] public int MinimumCount { get; set; } = 5;
    [Range(1, 10)] public double Threshold { get; set; } = 3;
    public bool IncludeNormal { get; set; }
}

public record AnomalyAssessment(bool IsAnomaly, long? Observed, double? Expected,
    double? StandardDeviation, double? Score, int AvailableWindows, string Explanation);

public record AnomalyDto(Guid ServiceId, string ServiceName, DateTime From, DateTime To,
    IReadOnlyList<long?> Baseline, AnomalyAssessment Assessment);
