
using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.DTOs.Incidents;

public class AssignIncidentDto
{
    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string AssignedTeam { get; set; } = string.Empty;

    [StringLength(1000)]
    public string? Notes { get; set; }
}
