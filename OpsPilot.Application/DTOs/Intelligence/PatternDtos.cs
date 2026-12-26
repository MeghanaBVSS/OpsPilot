using System.ComponentModel.DataAnnotations;
using OpsPilot.Application.Exceptions;
using OpsPilot.Domain.Enums;

namespace OpsPilot.Application.DTOs.Intelligence;

public class PageQuery
{
    [Range(1, 1000000)] public int PageNumber { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;
    public int Offset() => (PageNumber - 1) * PageSize;
}

public class WindowQuery : PageQuery
{
    public Guid? ServiceId { get; set; }
    public DateTimeOffset? FromDate { get; set; }
    public DateTimeOffset? ToDate { get; set; }

    public (DateTime From, DateTime To) Bounds(DateTime now)
    {
        var to = ToDate?.UtcDateTime ?? now;
        if (ServiceId == Guid.Empty || to < DateTime.MinValue.AddDays(1))
            throw new BusinessRuleException("Invalid service or time window.");
        var from = FromDate?.UtcDateTime ?? to.AddDays(-1);
        if (from >= to || to - from > TimeSpan.FromDays(90))
            throw new BusinessRuleException("Specify a positive window of at most 90 days.");
        return (from, to);
    }
}

public enum PatternOrder { Occurrences, FirstSeen, LastSeen, Severity }

public sealed class PatternQuery : WindowQuery
{
    public LogLevel? Level { get; set; }
    [Range(1, int.MaxValue)] public int MinOccurrences { get; set; } = 1;
    public bool EmergingOnly { get; set; }
    public PatternOrder SortBy { get; set; }
    public bool SortDescending { get; set; } = true;
}

public sealed class TrendQuery : WindowQuery
{
    [Range(1, 1440)] public int IntervalMinutes { get; set; } = 60;
}

public sealed class ErrorPatternDto
{
    public required string PatternId { get; init; }
    public Guid ServiceId { get; init; }
    public required string ServiceName { get; init; }
    public long Occurrences { get; init; }
    public DateTime FirstSeen { get; init; }
    public DateTime LastSeen { get; init; }
    public LogLevel Severity { get; init; }
    public Guid RepresentativeLogId { get; init; }
}

public record ErrorTrendDto(Guid ServiceId, string ServiceName, DateTime From, DateTime To,
    long Errors, long Critical)
{
    public long Total => Errors + Critical;
}
