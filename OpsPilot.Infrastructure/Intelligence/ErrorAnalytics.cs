using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Intelligence;

public sealed class ErrorAnalytics(OpsPilotDbContext db, TimeProvider clock) : IErrorAnalytics
{
    public async Task<PagedResult<ErrorPatternDto>> PatternsAsync(
        PatternQuery query, string? patternId, CancellationToken token)
    {
        var (from, to) = query.Bounds(clock.GetUtcNow().UtcDateTime);
        var logs = db.ApplicationLogs.AsNoTracking()
            .Where(x => x.ErrorFingerprint != null && x.LoggedAt >= from && x.LoggedAt < to);
        if (query.ServiceId is Guid service) logs = logs.Where(x => x.ServiceId == service);
        if (query.Level is LogLevel level)
        {
            if (level is not (LogLevel.Error or LogLevel.Critical))
                throw new BusinessRuleException("Level must be Error or Critical.");
            logs = logs.Where(x => x.Level == level);
        }
        if (patternId != null)
        {
            if (patternId.Length != 64 || !patternId.All(char.IsAsciiHexDigit))
                throw new BusinessRuleException("Expected a 64-character hexadecimal pattern ID.");
            var key = patternId.ToLowerInvariant();
            logs = logs.Where(x => x.ErrorFingerprint == key);
        }
        if (query.EmergingOnly)
            logs = logs.Where(x => !db.ApplicationLogs.Any(old =>
                old.ErrorFingerprint == x.ErrorFingerprint && old.LoggedAt < from));

        var groups = logs.GroupBy(x => new { x.ErrorFingerprint, x.ServiceId, x.Service.Name })
            .Where(g => g.LongCount() >= query.MinOccurrences);
        var total = await groups.CountAsync(token);
        var rows = groups.Select(g => new ErrorPatternDto
        {
            PatternId = g.Key.ErrorFingerprint!,
            ServiceId = g.Key.ServiceId,
            ServiceName = g.Key.Name,
            Occurrences = g.LongCount(),
            FirstSeen = g.Min(x => x.LoggedAt),
            LastSeen = g.Max(x => x.LoggedAt),
            Severity = g.Max(x => x.Level),
            RepresentativeLogId = g.OrderByDescending(x => x.LoggedAt).ThenBy(x => x.Id)
                .Select(x => x.Id).First()
        });
        var desc = query.SortDescending;
        var ordered = query.SortBy switch
        {
            PatternOrder.FirstSeen => desc ? rows.OrderByDescending(x => x.FirstSeen) : rows.OrderBy(x => x.FirstSeen),
            PatternOrder.LastSeen => desc ? rows.OrderByDescending(x => x.LastSeen) : rows.OrderBy(x => x.LastSeen),
            PatternOrder.Severity => desc ? rows.OrderByDescending(x => x.Severity) : rows.OrderBy(x => x.Severity),
            _ => desc ? rows.OrderByDescending(x => x.Occurrences) : rows.OrderBy(x => x.Occurrences)
        };
        var items = await ordered.ThenBy(x => x.PatternId)
            .Skip(query.Offset()).Take(query.PageSize).ToListAsync(token);
        return new() { Items = items, TotalCount = total, PageNumber = query.PageNumber, PageSize = query.PageSize };
    }

    public async Task<PagedResult<ErrorTrendDto>> TrendsAsync(TrendQuery query, CancellationToken token)
    {
        var (from, to) = query.Bounds(clock.GetUtcNow().UtcDateTime);
        var width = query.IntervalMinutes;
        var (page, total) = await ErrorSeries.ReadAsync(db, query.ServiceId, from, to, width, query, token);
        return new()
        {
            TotalCount = total, PageNumber = query.PageNumber, PageSize = query.PageSize,
            Items = page.Select(x =>
            {
                var start = from.AddMinutes(x.Bucket * width);
                var end = to - start < TimeSpan.FromMinutes(width) ? to : start.AddMinutes(width);
                return new ErrorTrendDto(x.ServiceId, x.Name, start, end, x.Errors, x.Critical);
            }).ToList()
        };
    }
}
