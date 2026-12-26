
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Logs;

public class ApplicationLogDto
{
    public Guid Id { get; set; }

    public Guid ServiceId { get; set; }

    public string ServiceName { get; set; } = string.Empty;

    public LogLevel Level { get; set; }

    public string Message { get; set; } = string.Empty;

    public string? Exception { get; set; }

    public string? StackTrace { get; set; }

    public string? Source { get; set; }

    public string? TraceId { get; set; }

    public string? CorrelationId { get; set; }

    public string? MetadataJson { get; set; }

    public DateTime LoggedAt { get; set; }
}
