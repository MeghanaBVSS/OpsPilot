
using System.ComponentModel.DataAnnotations;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Logs;

public class CreateLogDto
{
    [Required]
    public Guid ServiceId { get; set; }

    [Required]
    [EnumDataType(typeof(LogLevel))]
    public LogLevel? Level { get; set; }

    [Required]
    [StringLength(4000, MinimumLength = 1)]
    public string Message { get; set; } = string.Empty;

    [StringLength(8000)]
    public string? Exception { get; set; }

    [StringLength(16000)]
    public string? StackTrace { get; set; }

    [StringLength(250)]
    public string? Source { get; set; }

    [StringLength(128)]
    public string? TraceId { get; set; }

    [StringLength(128)]
    public string? CorrelationId { get; set; }

    [StringLength(16000)]
    public string? MetadataJson { get; set; }

    public DateTime? LoggedAt { get; set; }
}
