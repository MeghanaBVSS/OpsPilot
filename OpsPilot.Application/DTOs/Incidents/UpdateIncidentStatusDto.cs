
using System.ComponentModel.DataAnnotations;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Incidents;

public class UpdateIncidentStatusDto
{
    [Required]
    [EnumDataType(typeof(IncidentStatus))]
    public IncidentStatus? Status { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }
}
