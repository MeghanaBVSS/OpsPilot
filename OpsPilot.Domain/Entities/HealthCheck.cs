
using OpsPilot.Domain.Common;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Domain.Entities;

public class HealthCheck : BaseEntity
{
    public Guid ServiceId { get; set; }

    public ServiceStatus Status { get; set; }

    public bool IsSuccessful { get; set; }

    public long ResponseTimeMs { get; set; }

    public int? HttpStatusCode { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;

    public MonitoredService Service { get; set; } = null!;
}
