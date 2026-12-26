using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.Security;

public sealed class KeyRequest
{
    [Required, MaxLength(80)] public required string Label { get; init; }
    [Range(1, 365)] public int LifetimeDays { get; init; } = 90;
}

public record KeyInfo(Guid Id, Guid ServiceId, string Label, DateTime CreatedAt, DateTime ExpiresAt, DateTime? RevokedAt);
public record KeyIdentity(Guid Id, Guid ServiceId);
public interface IServiceKeys
{
    Task<KeyIdentity?> AuthenticateAsync(string raw, CancellationToken token);
    Task<List<KeyInfo>> ListAsync(Guid serviceId, int offset, int size, CancellationToken token);
    Task<(KeyInfo Info, string Secret)?> IssueAsync(Guid serviceId, Guid? replacing, KeyRequest request, CancellationToken token);
    Task<bool> RevokeAsync(Guid serviceId, Guid id, CancellationToken token);
}
