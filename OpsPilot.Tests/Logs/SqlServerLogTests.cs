using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Logs;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Enums;
using OpsPilot.Infrastructure.Logs;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests.Logs;

[Collection("Local SQL Server")]
public class SqlServerLogTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task LogQueriesRoundTripInsideRolledBackTransaction()
    {
        var connection = Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER");
        Assert.False(string.IsNullOrWhiteSpace(connection));
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseSqlServer(connection).Options;
        await using var db = new OpsPilotDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var service = new MonitoredService
            {
                Name = $"LogTest-{Guid.NewGuid():N}",
                ServiceType = ServiceType.RestApi,
                IsActive = false
            };
            db.MonitoredServices.Add(service);
            await db.SaveChangesAsync();

            var manager = new LogManager(db);
            var entry = new CreateLogDto
            {
                ServiceId = service.Id,
                Level = LogLevel.Error,
                CorrelationId = service.Name,
                Message = "Synthetic SQL integration test"
            };
            var created = await manager.CreateAsync(entry);
            Assert.Equal(2, await manager.CreateBatchAsync(new() { Logs = [entry, entry] }));
            db.ChangeTracker.Clear();

            var saved = await manager.GetByIdAsync(created.Id);
            Assert.NotNull(saved);
            Assert.Equal(DateTimeKind.Utc, saved.LoggedAt.Kind);
            Assert.Equal(created.LoggedAt, saved.LoggedAt);
            var page = await manager.GetByCorrelationIdAsync(service.Name);
            Assert.Equal(3, page.TotalCount);
            var filtered = await manager.GetAllAsync(new()
            {
                ServiceId = service.Id,
                Search = "Synthetic",
                MinimumLevel = LogLevel.Warning,
                FromDate = created.LoggedAt
            });
            Assert.Equal(3, filtered.TotalCount);
            Assert.True((await manager.GetStatisticsAsync()).ErrorLogs >= 3);
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }
}
