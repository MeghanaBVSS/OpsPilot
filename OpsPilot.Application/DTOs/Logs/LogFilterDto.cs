
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Logs;

public class LogFilterDto
{
    public Guid? ServiceId { get; set; }

    public LogLevel? Level { get; set; }

    public LogLevel? MinimumLevel { get; set; }

    public string? Search { get; set; }

    public string? Source { get; set; }

    public string? TraceId { get; set; }

    public string? CorrelationId { get; set; }

    public DateTime? FromDate { get; set; }

    public DateTime? ToDate { get; set; }

    public bool? HasException { get; set; }

    public int PageNumber { get; set; } = 1;

    public int PageSize { get; set; } = 20;

    public string SortBy { get; set; } = "LoggedAt";

    public bool SortDescending { get; set; } = true;
}
