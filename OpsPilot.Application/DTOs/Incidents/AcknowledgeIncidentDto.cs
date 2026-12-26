
using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.DTOs.Incidents;

public class AcknowledgeIncidentDto
{
    [StringLength(1000)]
    public string? Notes { get; set; }
}
