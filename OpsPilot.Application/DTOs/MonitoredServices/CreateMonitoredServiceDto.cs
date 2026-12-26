
using System.ComponentModel.DataAnnotations;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.MonitoredServices;

public class CreateMonitoredServiceDto
{
    [Required]
    [StringLength(150)]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000)]
    public string? Description { get; set; }

    [EnumDataType(typeof(ServiceType))]
    public ServiceType ServiceType { get; set; }

    [Required]
    [StringLength(50)]
    public string Environment { get; set; } = "Development";

    [Url]
    [StringLength(2048)]
    public string? HealthCheckUrl { get; set; }

    [Range(5, 3600)]
    public int CheckIntervalSeconds { get; set; } = 30;

    [Range(1, 120)]
    public int TimeoutSeconds { get; set; } = 5;

    [Range(1, 20)]
    public int FailureThreshold { get; set; } = 3;

    [StringLength(150)]
    public string? OwnerTeam { get; set; }
}
