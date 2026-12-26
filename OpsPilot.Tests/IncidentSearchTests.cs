using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Incidents;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Incidents;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Tests;

public class IncidentSearchTests
{
    [Fact]
    public async Task DisplayNumberMatchesPrefixBeforePagingAndPreservesExistingSearch()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new OpsPilotDbContext(new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var service = new MonitoredService { Name = "Synthetic" };
        const string first = "INC-20261226-abcdef12000000000000000000000001";
        db.Incidents.AddRange(
            new Incident { Service = service, IncidentNumber = first, Title = "Payments" },
            new Incident { Service = service, IncidentNumber = "INC-20261225-ABCDEF12000000000000000000000002", Title = "Orders" },
            new Incident { Service = service, IncidentNumber = "INC-20261226-00000000abcdef120000000000000003", Title = "Cart" });
        await db.SaveChangesAsync();
        var manager = new IncidentManager(db);
        async Task<int> Count(string term) =>
            (await manager.GetAllAsync(new IncidentFilterDto { Search = term, PageSize = 1 })).TotalCount;
        Assert.Equal(2, await Count("INC-ABCDEF12"));
        Assert.Equal(2, await Count(" inc-abcdef12 "));
        Assert.Equal(1, await Count(first));
        Assert.Equal(1, await Count("Orders"));
        Assert.Equal(0, await Count("INC-AAAAAAAA"));
    }
}
