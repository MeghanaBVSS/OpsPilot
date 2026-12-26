using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Utilities;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Intelligence;

/// <summary>Run in a fresh scope. The null fingerprint is the durable pending-work marker.</summary>
public sealed class PatternBackfill(OpsPilotDbContext db)
{
    public async Task<int> ProcessAsync(int batchSize, CancellationToken token)
    {
        if (batchSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(batchSize));
        var pending = await db.ApplicationLogs.AsNoTracking()
            .Where(x => x.ErrorFingerprint == null && x.Level >= LogLevel.Error)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Take(batchSize)
            .Select(x => new { x.Id, x.ServiceId, x.Message, x.Exception, x.Source })
            .ToListAsync(token);

        foreach (var row in pending)
        {
            token.ThrowIfCancellationRequested();
            var fingerprint = ErrorFingerprint.Generate(row.ServiceId, row.Message, row.Exception, row.Source);
            var entry = db.Attach(new ApplicationLog { Id = row.Id });
            entry.Property(x => x.ErrorFingerprint).CurrentValue = fingerprint;
        }
        if (pending.Count == 0) return 0;
        try
        {
            // The concurrency token requires the old value to still be NULL in each UPDATE.
            return await db.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another worker won. EF rolls back the batch and the next scope re-reads the pending index.
            db.ChangeTracker.Clear();
            return 0;
        }
    }
}
