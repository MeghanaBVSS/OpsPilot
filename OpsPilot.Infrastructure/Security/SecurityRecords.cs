using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using OpsPilot.Domain.Entities;

namespace OpsPilot.Infrastructure.Security;

public sealed class OperatorUser : IdentityUser
{
    [MaxLength(100)] public required string DisplayName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// One login owns one family. All descendants share its absolute expiry and revocation.
public sealed class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string UserId { get; set; }
    public OperatorUser User { get; set; } = null!;
    [MaxLength(128)] public required string SecurityStamp { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public sealed class RefreshGrant
{
    [Key, MaxLength(64)] public required string TokenHash { get; set; }
    public Guid SessionId { get; set; }
    public UserSession Session { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

public sealed class ServiceApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServiceId { get; set; }
    public MonitoredService Service { get; set; } = null!;
    [MaxLength(64)] public required string KeyHash { get; set; }
    [MaxLength(80)] public required string Label { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    [ConcurrencyCheck] public DateTime? RevokedAt { get; set; }
}

public sealed class SecurityAuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedAt { get; set; }
    [MaxLength(100)] public required string Action { get; set; }
    [MaxLength(128)] public string? ActorId { get; set; }
    public Guid? ResourceId { get; set; }
    public int StatusCode { get; set; }
    [MaxLength(128)] public required string TraceId { get; set; }
}
