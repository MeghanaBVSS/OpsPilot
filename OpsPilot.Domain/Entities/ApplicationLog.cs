
using OpsPilot.Domain.Common;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Domain.Entities;

public class ApplicationLog : BaseEntity
{
    public Guid ServiceId { get; set; }

    public LogLevel Level { get; set; }

    public string Message { get; set; } = string.Empty;

    public string? Exception { get; set; }

    public string? StackTrace { get; set; }

    public string? Source { get; set; }

    public string? TraceId { get; set; }

    public string? CorrelationId { get; set; }

    public string? MetadataJson { get; set; }

    public string? ErrorFingerprint { get; set; }

    public DateTime LoggedAt { get; set; }
        = DateTime.UtcNow;

    public MonitoredService Service { get; set; } = null!;
}
