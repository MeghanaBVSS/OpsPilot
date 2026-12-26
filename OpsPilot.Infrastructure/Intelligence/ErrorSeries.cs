using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Intelligence;

internal sealed class ErrorSeries
{
    public Guid ServiceId { get; init; }
    public required string Name { get; init; }
    public int Bucket { get; init; }
    public long Errors { get; init; }
    public long Critical { get; init; }

    public static async Task<(List<ErrorSeries> Rows, int Total)> ReadAsync(OpsPilotDbContext db, Guid? serviceId,
        DateTime from, DateTime to, int minutes, PageQuery? trendPage, CancellationToken token)
    {
        var logs = db.ApplicationLogs.AsNoTracking().Where(x => x.LoggedAt >= from && x.LoggedAt < to);
        if (serviceId is Guid id) logs = logs.Where(x => x.ServiceId == id);
        if (trendPage != null) logs = logs.Where(x => x.Level >= LogLevel.Error);
        if (!db.Database.IsSqlServer())
            return await PortableBucketsAsync(logs, from, minutes, trendPage, token);

        // DATEDIFF counts minute boundaries. Correct for starts partway through a minute.
        var events = logs.Select(x => new { x.ServiceId, x.Service.Name, x.Level,
                Bucket = (EF.Functions.DateDiffMinute(from, x.LoggedAt) -
                    (x.LoggedAt < from.AddMinutes(EF.Functions.DateDiffMinute(from, x.LoggedAt)) ? 1 : 0)) / minutes });

        var buckets = events.GroupBy(x => new { x.ServiceId, x.Name, x.Bucket })
            .Select(g => new ErrorSeries
            {
                ServiceId = g.Key.ServiceId, Name = g.Key.Name, Bucket = g.Key.Bucket,
                Errors = g.LongCount(x => x.Level == LogLevel.Error),
                Critical = g.LongCount(x => x.Level == LogLevel.Critical)
            });
        if (trendPage == null)
        {
            var rows = await buckets.ToListAsync(token);
            return (rows, rows.Count);
        }
        var total = await buckets.CountAsync(token);
        var page = await buckets.OrderByDescending(x => x.Bucket).ThenBy(x => x.ServiceId)
            .Skip(trendPage.Offset()).Take(trendPage.PageSize).ToListAsync(token);
        return (page, total);
    }

    // SQLite's floating-point date arithmetic loses ticks at exact bucket boundaries.
    // Stream a narrow projection and keep just the counters for each observed interval.
    private static async Task<(List<ErrorSeries>, int)> PortableBucketsAsync(IQueryable<ApplicationLog> logs,
        DateTime from, int minutes, PageQuery? page, CancellationToken token)
    {
        var counts = new Dictionary<(Guid Id, string Name, int Bucket), (long Errors, long Critical)>();
        var events = logs.Select(x => new { x.ServiceId, x.Service.Name, x.Level, x.LoggedAt });
        await foreach (var row in events.AsAsyncEnumerable().WithCancellation(token))
        {
            var index = (int)((row.LoggedAt - from).Ticks / (TimeSpan.TicksPerMinute * minutes));
            var key = (row.ServiceId, row.Name, index);
            var value = counts.GetValueOrDefault(key);
            if (row.Level == LogLevel.Error) value.Errors++;
            if (row.Level == LogLevel.Critical) value.Critical++;
            counts[key] = value;
        }
        var rows = counts.Select(x => new ErrorSeries
        {
            ServiceId = x.Key.Id, Name = x.Key.Name, Bucket = x.Key.Bucket,
            Errors = x.Value.Errors, Critical = x.Value.Critical
        });
        if (page != null) rows = rows.OrderByDescending(x => x.Bucket).ThenBy(x => x.ServiceId)
            .Skip(page.Offset()).Take(page.PageSize);
        return (rows.ToList(), counts.Count);
    }
}
