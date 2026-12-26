using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Security;

public sealed class ServiceKeys(OpsPilotDbContext db, TimeProvider clock) : IServiceKeys
{
    private const string Prefix = "opsk_";
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<KeyIdentity?> AuthenticateAsync(string raw, CancellationToken token)
    {
        if (raw.Length != Prefix.Length + 64 || !raw.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var hash = OpaqueSecrets.Hash(raw);
        var now = Now;
        return await db.ServiceApiKeys.AsNoTracking().Where(k => k.KeyHash == hash &&
                k.RevokedAt == null && k.ExpiresAt > now && k.Service.IsActive)
            .Select(k => new KeyIdentity(k.Id, k.ServiceId)).SingleOrDefaultAsync(token);
    }

    public Task<List<KeyInfo>> ListAsync(Guid serviceId, int offset, int size, CancellationToken token)
        => db.ServiceApiKeys.AsNoTracking().Where(k => k.ServiceId == serviceId)
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id).Skip(offset).Take(size)
            .Select(k => new KeyInfo(k.Id, k.ServiceId, k.Label, k.CreatedAt, k.ExpiresAt, k.RevokedAt))
            .ToListAsync(token);

    public async Task<(KeyInfo Info, string Secret)?> IssueAsync(Guid serviceId, Guid? replacing, KeyRequest request,
        CancellationToken token)
    {
        if (!await db.MonitoredServices.AnyAsync(x => x.Id == serviceId, token)) return null;
        var now = Now;
        if (replacing.HasValue)
        {
            var previous = await db.ServiceApiKeys.SingleOrDefaultAsync(k => k.ServiceId == serviceId &&
                k.Id == replacing.Value && k.RevokedAt == null, token);
            if (previous == null) return null;
            previous.RevokedAt = now;
        }

        var raw = Prefix + OpaqueSecrets.Generate();
        var key = new ServiceApiKey
        {
            ServiceId = serviceId, Label = request.Label.Trim(), KeyHash = OpaqueSecrets.Hash(raw),
            CreatedAt = now, ExpiresAt = now.AddDays(request.LifetimeDays)
        };
        db.ServiceApiKeys.Add(key);
        try
        {
            // The old key's concurrency check and new insert commit together.
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The key has already been revoked.");
        }
        return (new KeyInfo(key.Id, serviceId, key.Label, now, key.ExpiresAt, null), raw);
    }

    public async Task<bool> RevokeAsync(Guid serviceId, Guid id, CancellationToken token)
    {
        var now = Now;
        return await db.ServiceApiKeys.Where(k => k.Id == id && k.ServiceId == serviceId && k.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(k => k.RevokedAt, now), token) == 1;
    }
}
