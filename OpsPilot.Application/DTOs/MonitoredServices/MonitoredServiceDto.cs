
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.MonitoredServices;

public class MonitoredServiceDto
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public ServiceType ServiceType { get; set; }

    public string Environment { get; set; } = string.Empty;

    public string? HealthCheckUrl { get; set; }

    public ServiceStatus Status { get; set; }

    public int CheckIntervalSeconds { get; set; }

    public int TimeoutSeconds { get; set; }

    public int FailureThreshold { get; set; }

    public bool IsActive { get; set; }

    public string? OwnerTeam { get; set; }

    public DateTime? LastCheckedAt { get; set; }

    public DateTime? LastStatusChangedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}
