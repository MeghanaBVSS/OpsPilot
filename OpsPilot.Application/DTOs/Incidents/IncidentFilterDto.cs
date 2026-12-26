
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Incidents;

public class IncidentFilterDto
{
    public string? Search { get; set; }

    public IncidentStatus? Status { get; set; }

    public IncidentSeverity? Severity { get; set; }

    public Guid? ServiceId { get; set; }

    public string? AssignedTeam { get; set; }

    public DateTime? FromDate { get; set; }

    public DateTime? ToDate { get; set; }

    public bool? IsAutomaticallyCreated { get; set; }

    public int PageNumber { get; set; } = 1;

    public int PageSize { get; set; } = 10;

    public string SortBy { get; set; } = "DetectedAt";

    public bool SortDescending { get; set; } = true;
}
