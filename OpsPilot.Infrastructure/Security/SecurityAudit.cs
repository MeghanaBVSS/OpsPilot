using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Security;

public sealed class SecurityAudit(OpsPilotDbContext db) : ISecurityAudit
{
    public async Task WriteAsync(AuditEntry entry, CancellationToken token)
    {
        db.SecurityAuditEvents.Add(new SecurityAuditEvent
        {
            CreatedAt = entry.CreatedAt, Action = entry.Action, ActorId = entry.ActorId,
            ResourceId = entry.ResourceId, StatusCode = entry.StatusCode, TraceId = entry.TraceId
        });
        await db.SaveChangesAsync(token);
    }

    public Task<List<AuditEntry>> ListAsync(int offset, int limit, CancellationToken token)
        => db.SecurityAuditEvents.AsNoTracking().OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Skip(offset).Take(limit).Select(a => new AuditEntry(a.CreatedAt, a.Action,
                a.ActorId, a.ResourceId, a.StatusCode, a.TraceId)).ToListAsync(token);
}
