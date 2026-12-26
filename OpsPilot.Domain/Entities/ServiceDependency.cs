
using OpsPilot.Domain.Common;

namespace OpsPilot.Domain.Entities;

public class ServiceDependency : BaseEntity
{
    public Guid ServiceId { get; set; }

    public Guid DependsOnServiceId { get; set; }

    public bool IsCritical { get; set; } = true;

    public string? Description { get; set; }

    public MonitoredService Service { get; set; } = null!;

    public MonitoredService DependsOnService { get; set; } = null!;
}
