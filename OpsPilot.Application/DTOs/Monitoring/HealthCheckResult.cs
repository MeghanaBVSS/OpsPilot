
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Monitoring;

public class HealthCheckResult
{
    public bool IsSuccessful { get; set; }

    public ServiceStatus Status { get; set; }

    public long ResponseTimeMs { get; set; }

    public int? HttpStatusCode { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTime CheckedAt { get; set; }
        = DateTime.UtcNow;
}
