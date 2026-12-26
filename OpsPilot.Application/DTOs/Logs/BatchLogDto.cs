
using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.DTOs.Logs;

public class BatchLogDto
{
    [Required]
    [MinLength(1)]
    [MaxLength(500)]
    public List<CreateLogDto> Logs { get; set; } = new();
}
