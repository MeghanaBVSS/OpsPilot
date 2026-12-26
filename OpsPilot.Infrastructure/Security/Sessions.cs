using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Security;

internal static class OpaqueSecrets
{
    internal static string Generate() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}

public sealed class Sessions(OpsPilotDbContext db, UserManager<OperatorUser> users,
    SessionOptions options, TimeProvider clock) : ISessions
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IssuedSession> StartAsync(string userId, string stamp, CancellationToken token)
    {
        var user = await users.FindByIdAsync(userId) ?? throw new InvalidOperationException();
        var session = new UserSession
        {
            UserId = userId, SecurityStamp = stamp, CreatedAt = Now, ExpiresAt = Now.AddDays(options.RefreshDays)
        };
        db.UserSessions.Add(session);
        return await IssueAsync(session, user, token);
    }

    private async Task<IssuedSession> IssueAsync(UserSession session, OperatorUser user, CancellationToken token)
    {
        var raw = OpaqueSecrets.Generate();
        db.RefreshGrants.Add(new RefreshGrant
        {
            SessionId = session.Id, TokenHash = OpaqueSecrets.Hash(raw), CreatedAt = Now
        });
        var roles = await users.GetRolesAsync(user);
        await db.SaveChangesAsync(token);
        return new IssuedSession
        {
            Id = session.Id, UserId = session.UserId, ExpiresAt = session.ExpiresAt, Roles = roles, RefreshToken = raw
        };
    }

    public async Task<(IssuedSession? Session, Guid? ReplayedFamily)> RotateAsync(string refreshToken, CancellationToken token)
    {
        if (refreshToken.Length != 64) return (null, null);
        var hash = OpaqueSecrets.Hash(refreshToken);
        var now = Now;
        await using var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(token) : null;

        // Conditional write first. Only one request can consume a grant, even across API instances.
        var grant = db.RefreshGrants.Where(g => g.TokenHash == hash);
        var claimed = await grant.Where(g => g.UsedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(g => g.UsedAt, now), token);
        var row = await grant.AsNoTracking().Include(g => g.Session).ThenInclude(s => s.User)
            .SingleOrDefaultAsync(token);
        if (row == null) return (null, null);
        var session = row.Session;
        IssuedSession? next = null;
        if (claimed == 0 || session.RevokedAt != null || session.ExpiresAt <= now ||
            !session.User.IsActive || session.SecurityStamp != session.User.SecurityStamp ||
            await users.IsLockedOutAsync(session.User))
            await RevokeAsync(session.UserId, session.Id, token);
        else
            next = await IssueAsync(session, session.User, token);

        if (tx != null) await tx.CommitAsync(token);
        return (next, claimed == 0 ? session.Id : null);
    }

    public async Task<bool> IsValidAsync(string userId, Guid sessionId, CancellationToken token)
    {
        var now = Now;
        var state = await db.UserSessions.AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now
                && s.User.IsActive && s.SecurityStamp == s.User.SecurityStamp)
            .Select(s => new { s.User.LockoutEnd, s.User.LockoutEnabled }).SingleOrDefaultAsync(token);
        return state != null && (!state.LockoutEnabled || state.LockoutEnd == null || state.LockoutEnd <= clock.GetUtcNow());
    }

    public async Task<bool> RevokeAsync(string userId, Guid sessionId, CancellationToken token)
    {
        var now = Now;
        return await db.UserSessions.Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now), token) == 1;
    }

    public Task<List<SessionInfo>> ListAsync(string userId, CancellationToken token)
    {
        var now = Now;
        return db.UserSessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.CreatedAt).Select(s => new SessionInfo(s.Id, s.CreatedAt, s.ExpiresAt))
            .ToListAsync(token);
    }
}
