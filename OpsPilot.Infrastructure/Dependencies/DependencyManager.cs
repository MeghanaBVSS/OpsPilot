using System.Data;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.DTOs.Dependencies;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services;
using OpsPilot.Domain.Entities;
using OpsPilot.Domain.Rules;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Dependencies;

public sealed class DependencyManager(OpsPilotDbContext db) : IDependencyManager
{
    public async Task<DependencyDto?> CreateAsync(CreateDependencyDto request, CancellationToken token)
    {
        var from = request.ServiceId;
        var to = request.DependsOnServiceId;
        if (from == Guid.Empty || to == Guid.Empty)
            throw new BusinessRuleException("Both service IDs are required.");
        if (from == to)
            throw new BusinessRuleException("A service cannot depend on itself.");

        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
            : null;

        var found = await db.MonitoredServices.CountAsync(s => s.Id == from || s.Id == to, token);
        if (found != 2) return null;

        // Serialize topology edits, including inserts into gaps. Two concurrent opposing
        // edges must not both validate against the same old graph. SQLite serializes writers.
        var source = db.Database.IsSqlServer()
            ? db.ServiceDependencies.FromSqlRaw("SELECT * FROM [ServiceDependencies] WITH (UPDLOCK, HOLDLOCK)")
            : db.ServiceDependencies.AsQueryable();
        var pairs = await source.AsNoTracking()
            .Select(e => new { e.ServiceId, e.DependsOnServiceId }).ToListAsync(token);

        if (pairs.Any(e => e.ServiceId == from && e.DependsOnServiceId == to))
            throw new ConflictException("This dependency already exists.");

        var graph = new DependencyGraph(pairs.Select(e => (e.ServiceId, e.DependsOnServiceId)));
        if (graph.WouldCreateCycle(from, to, token))
            throw new ConflictException("This dependency would create a directed cycle.");

        var edge = new ServiceDependency
        {
            ServiceId = from,
            DependsOnServiceId = to,
            IsCritical = request.IsCritical,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim()
        };
        db.ServiceDependencies.Add(edge);
        await db.SaveChangesAsync(token);
        if (transaction != null) await transaction.CommitAsync(token);
        return new(edge.Id, from, to, edge.IsCritical, edge.Description);
    }

    private IQueryable<DependencyDto> Edges => Project(OrderedEdges);

    private IQueryable<ServiceDependency> OrderedEdges => db.ServiceDependencies.AsNoTracking()
        .OrderBy(e => e.ServiceId).ThenBy(e => e.DependsOnServiceId);

    private static IQueryable<DependencyDto> Project(IQueryable<ServiceDependency> edges) => edges
        .Select(e => new DependencyDto(e.Id, e.ServiceId, e.DependsOnServiceId, e.IsCritical, e.Description));

    public async Task<IReadOnlyList<DependencyDto>> GetAllAsync(CancellationToken token)
        => await Edges.ToListAsync(token);

    public Task<DependencyDto?> GetByIdAsync(Guid id, CancellationToken token)
        => Project(db.ServiceDependencies.AsNoTracking().Where(e => e.Id == id)).FirstOrDefaultAsync(token);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken token)
        => await db.ServiceDependencies.Where(e => e.Id == id).ExecuteDeleteAsync(token) == 1;

    public async Task<DependencyGraphDto> GetGraphAsync(CancellationToken token)
    {
        var (nodes, edges) = await ReadGraphAsync(Edges, token);
        var graph = new DependencyGraph(edges.Select(e => (e.ServiceId, e.DependsOnServiceId)));
        return new(nodes, edges, graph.HasCycle(token));
    }

    public async Task<IReadOnlyList<DependencyStepDto>?> GetChainsAsync(Guid serviceId, CancellationToken token)
        => (await ReadAnalysisAsync(token)).GetChains(serviceId, token);

    public async Task<BlastRadiusDto?> GetBlastRadiusAsync(Guid serviceId, CancellationToken token)
        => (await ReadAnalysisAsync(token)).GetBlastRadius(serviceId, token);

    private async Task<DependencyAnalysis> ReadAnalysisAsync(CancellationToken token)
    {
        var pairs = OrderedEdges
            .Select(e => new { e.ServiceId, e.DependsOnServiceId });
        var (nodes, edges) = await ReadGraphAsync(pairs, token);
        var graph = new DependencyGraph(edges.Select(e => (e.ServiceId, e.DependsOnServiceId)));
        return new(nodes.ToDictionary(n => n.Id), graph);
    }

    // Keep the two projections consistent even if services change during the read.
    // Release the transaction before traversal and response serialization.
    private async Task<(List<ServiceNodeDto>, List<T>)> ReadGraphAsync<T>(
        IQueryable<T> edges, CancellationToken token)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
            : null;
        var nodes = await db.MonitoredServices.AsNoTracking().OrderBy(s => s.Id)
            .Select(s => new ServiceNodeDto(s.Id, s.Name, s.Environment, s.ServiceType,
                s.IsActive, s.Status, s.LastCheckedAt.HasValue
                    ? DateTime.SpecifyKind(s.LastCheckedAt.Value, DateTimeKind.Utc)
                    : null))
            .ToListAsync(token);
        var links = await edges.ToListAsync(token);
        if (transaction != null) await transaction.CommitAsync(token);
        return (nodes, links);
    }
}
