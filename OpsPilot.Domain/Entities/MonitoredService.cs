
using OpsPilot.Domain.Common;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Domain.Entities;

public class MonitoredService : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public ServiceType ServiceType { get; set; }

    public string Environment { get; set; } = "Development";

    public string? HealthCheckUrl { get; set; }

    public ServiceStatus Status { get; set; }
        = ServiceStatus.Unknown;

    public int CheckIntervalSeconds { get; set; } = 30;

    public int TimeoutSeconds { get; set; } = 5;

    public int FailureThreshold { get; set; } = 3;

    public bool IsActive { get; set; } = true;

    public DateTime? LastCheckedAt { get; set; }

    public DateTime? LastStatusChangedAt { get; set; }

    public string? OwnerTeam { get; set; }

    public ICollection<HealthCheck> HealthChecks { get; set; }
        = new List<HealthCheck>();

    public ICollection<Incident> Incidents { get; set; }
        = new List<Incident>();

    public ICollection<Alert> Alerts { get; set; }
        = new List<Alert>();

    public ICollection<ApplicationLog> Logs { get; set; }
        = new List<ApplicationLog>();

    public ICollection<ServiceDependency> Dependencies { get; set; }
        = new List<ServiceDependency>();

    public ICollection<ServiceDependency> DependentServices { get; set; }
        = new List<ServiceDependency>();
}
