using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Intelligence;

public sealed class AnomalyManager(OpsPilotDbContext db, TimeProvider clock) : IAnomalyManager
{
    public async Task<PagedResult<AnomalyDto>> AnalyzeAsync(AnomalyQuery query, CancellationToken token)
    {
        var to = query.ToDate?.UtcDateTime ?? clock.GetUtcNow().UtcDateTime;
        var width = query.WindowMinutes;
        var count = query.BaselineWindows;
        var span = TimeSpan.FromMinutes((count + 1) * width);
        if (to.Ticks < span.Ticks || query.ServiceId == Guid.Empty || !double.IsFinite(query.Threshold))
            throw new BusinessRuleException("Invalid anomaly parameters.");

        var (rows, _) = await ErrorSeries.ReadAsync(db, query.ServiceId, to - span, to, width, null, token);
        var results = new List<AnomalyDto>();
        foreach (var service in rows.GroupBy(r => new { r.ServiceId, r.Name }))
        {
            token.ThrowIfCancellationRequested();
            var windows = new long?[count + 1];
            foreach (var row in service)
                windows[row.Bucket] = row.Errors + row.Critical;
            var history = windows[..count];
            var assessment = AnomalyDetector.Evaluate(windows[count], history, query.MinimumCount, query.Threshold);
            if (assessment.IsAnomaly || query.IncludeNormal)
                results.Add(new(service.Key.ServiceId, service.Key.Name, to.AddMinutes(-width), to, history, assessment));
        }
        if (rows.Count == 0 && query.IncludeNormal && query.ServiceId is Guid id)
        {
            var name = await db.MonitoredServices.Where(x => x.Id == id).Select(x => x.Name).SingleOrDefaultAsync(token);
            if (name != null)
            {
                var history = new long?[count];
                results.Add(new(id, name, to.AddMinutes(-width), to, history,
                    AnomalyDetector.Evaluate(null, history, query.MinimumCount, query.Threshold)));
            }
        }
        return new()
        {
            PageNumber = query.PageNumber, PageSize = query.PageSize, TotalCount = results.Count,
            Items = results.OrderByDescending(x => x.Assessment.Score).ThenBy(x => x.ServiceId)
                .Skip(query.Offset()).Take(query.PageSize).ToList()
        };
    }
}
