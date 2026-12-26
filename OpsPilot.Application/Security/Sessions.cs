namespace OpsPilot.Application.Security;

public sealed class SessionOptions
{
    public int AccessMinutes { get; init; } = 15;
    public int RefreshDays { get; init; } = 7;
}

public sealed class IssuedSession
{
    public required string UserId { get; init; }
    public required Guid Id { get; init; }
    public required string RefreshToken { get; init; }
    public required DateTime ExpiresAt { get; init; }
    public required IList<string> Roles { get; init; }
}

public record SessionInfo(Guid Id, DateTime CreatedAt, DateTime ExpiresAt);

public interface ISessions
{
    Task<IssuedSession> StartAsync(string userId, string stamp, CancellationToken token);
    Task<(IssuedSession? Session, Guid? ReplayedFamily)> RotateAsync(string refreshToken, CancellationToken token);
    Task<bool> IsValidAsync(string userId, Guid sessionId, CancellationToken token);
    Task<bool> RevokeAsync(string userId, Guid sessionId, CancellationToken token);
    Task<List<SessionInfo>> ListAsync(string userId, CancellationToken token);
}
