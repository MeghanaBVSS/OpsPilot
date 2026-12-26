namespace OpsPilot.Application.Security;

public record AuditEntry(DateTime CreatedAt, string Action, string? ActorId, Guid? ResourceId, int StatusCode, string TraceId);

public interface ISecurityAudit
{
    Task WriteAsync(AuditEntry entry, CancellationToken token);
    Task<List<AuditEntry>> ListAsync(int offset, int limit, CancellationToken token);
}
