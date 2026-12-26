
using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.DTOs.Incidents;

public class ResolveIncidentDto
{
    [Required]
    [StringLength(2000, MinimumLength = 10)]
    public string ResolutionNotes { get; set; }
        = string.Empty;
}
