using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Intelligence;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests.Intelligence;

public class BackfillTests
{
    [Fact]
    public async Task StaleBatchCannotOverwriteConcurrentWinnerAndRemainingWorkRetries()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlite(connection).Options;
        await using var stale = new OpsPilotDbContext(options);
        await stale.Database.EnsureCreatedAsync();
        var service = new MonitoredService { Name = "Concurrent" };
        var first = new ApplicationLog { ServiceId = service.Id, Level = LogLevel.Error, Message = "First" };
        var second = new ApplicationLog { ServiceId = service.Id, Level = LogLevel.Error, Message = "Second" };
        stale.AddRange(service, first, second);
        await stale.SaveChangesAsync();
        stale.ChangeTracker.Clear();

        // Interleave the competing commit after the read and immediately before the stale UPDATE.
        var winner = new string('a', 64);
        stale.SavingChanges += (_, _) =>
        {
            using var other = new OpsPilotDbContext(options);
            other.ApplicationLogs.Where(x => x.Id == first.Id)
                .ExecuteUpdate(setters => setters.SetProperty(x => x.ErrorFingerprint, winner));
        };
        Assert.Equal(0, await new PatternBackfill(stale).ProcessAsync(100, default));
        await using var retry = new OpsPilotDbContext(options);
        Assert.Equal(1, await new PatternBackfill(retry).ProcessAsync(100, default));
        var stored = await retry.ApplicationLogs.AsNoTracking().ToDictionaryAsync(x => x.Id);
        Assert.Equal(winner, stored[first.Id].ErrorFingerprint);
        Assert.NotNull(stored[second.Id].ErrorFingerprint);
    }

    [Fact]
    public async Task BatchesAreBoundedIdempotentAndPreserveLogContent()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>().UseSqlite(connection).Options;
        await using var db = new OpsPilotDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var service = new MonitoredService { Name = "Backfill" };
        db.Add(service);
        foreach (var level in new[] { LogLevel.Error, LogLevel.Critical, LogLevel.Warning })
            db.Add(new ApplicationLog { ServiceId = service.Id, Message = "order 123 timed out", Level = level });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var backfill = new PatternBackfill(db);
        Assert.Equal(1, await backfill.ProcessAsync(1, default));
        Assert.Equal(1, await backfill.ProcessAsync(100, default));
        Assert.Equal(0, await backfill.ProcessAsync(100, default));
        var stored = await db.ApplicationLogs.AsNoTracking().ToListAsync();
        Assert.All(stored, log => Assert.Equal("order 123 timed out", log.Message));
        Assert.Null(stored.Single(x => x.Level == LogLevel.Warning).ErrorFingerprint);
        var errors = stored.Where(x => x.Level >= LogLevel.Error).ToArray();
        Assert.NotNull(errors[0].ErrorFingerprint);
        Assert.Equal(errors[0].ErrorFingerprint, errors[1].ErrorFingerprint);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backfill.ProcessAsync(501, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backfill.ProcessAsync(1, new CancellationToken(true)));
    }
}
