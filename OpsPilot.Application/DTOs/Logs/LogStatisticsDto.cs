
namespace OpsPilot.Application.DTOs.Logs;

public class LogStatisticsDto
{
    public long TotalLogs { get; set; }

    public long TraceLogs { get; set; }

    public long DebugLogs { get; set; }

    public long InformationLogs { get; set; }

    public long WarningLogs { get; set; }

    public long ErrorLogs { get; set; }

    public long CriticalLogs { get; set; }

    public long LogsWithExceptions { get; set; }

    public long LogsLastHour { get; set; }

    public long LogsLast24Hours { get; set; }

    public double ErrorRatePercentage { get; set; }

    public int UniqueServices { get; set; }

    public int UniqueCorrelationIds { get; set; }
}
