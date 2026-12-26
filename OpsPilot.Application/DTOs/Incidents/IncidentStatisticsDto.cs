
namespace OpsPilot.Application.DTOs.Incidents;

public class IncidentStatisticsDto
{
    public int TotalIncidents { get; set; }

    public int ActiveIncidents { get; set; }

    public int ResolvedIncidents { get; set; }

    public int CriticalIncidents { get; set; }

    public int HighSeverityIncidents { get; set; }

    public int AutomaticallyCreatedIncidents { get; set; }

    public int TotalAlertOccurrences { get; set; }

    public int UniqueAlerts { get; set; }

    public double AlertReductionPercentage { get; set; }

    public double AverageResolutionTimeMinutes { get; set; }
}
