using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Security;

public sealed class Accounts(OpsPilotDbContext db, UserManager<OperatorUser> users, TimeProvider clock)
    : IAccounts
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<UserProfile?> FindAsync(string id)
        => await users.FindByIdAsync(id) is { } user ? await Profile(user) : null;

    private async Task<UserProfile> Profile(OperatorUser user) =>
        new(user.Id, user.Email!, user.DisplayName, user.IsActive, user.CreatedAt,
            user.UpdatedAt, await users.GetRolesAsync(user), user.LockoutEnd);

    public Task<List<UserProfile>> ListAsync(int offset, int limit, CancellationToken token)
        => db.Users.AsNoTracking().OrderBy(u => u.Id).Skip(offset).Take(limit)
            .Select(u => new UserProfile(u.Id, u.Email!, u.DisplayName, u.IsActive, u.CreatedAt,
                u.UpdatedAt, (from link in db.UserRoles join role in db.Roles on link.RoleId equals role.Id
                    where link.UserId == u.Id select role.Name!).ToList(), u.LockoutEnd))
            .ToListAsync(token);

    private static void ValidateRoles(string[] roles)
    {
        if (roles.Length == 0 || roles.Distinct().Count() != roles.Length || roles.Except(Roles.All).Any())
            throw new BusinessRuleException("Choose one or more distinct OpsPilot roles.");
    }

    public static void RequireSuccess(IdentityResult result)
    {
        if (result.Succeeded) return;
        // Identity descriptions can contain user-supplied values. Only surface known error codes.
        throw new BusinessRuleException("Identity validation failed. " +
            string.Join(", ", result.Errors.Select(e => e.Code)));
    }

    public async Task<UserProfile> CreateAsync(CreateUser request, CancellationToken token)
    {
        ValidateRoles(request.Roles);
        await using var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(token) : null;
        var user = new OperatorUser
        {
            Email = request.Email.Trim(), UserName = request.Email.Trim(),
            DisplayName = request.DisplayName.Trim(), CreatedAt = Now, UpdatedAt = Now
        };
        RequireSuccess(await users.CreateAsync(user, request.Password));
        RequireSuccess(await users.AddToRolesAsync(user, request.Roles));
        if (tx != null) await tx.CommitAsync(token);
        return await Profile(user);
    }

    public async Task<UserProfile?> UpdateAsync(string id, UpdateUser request, CancellationToken token)
    {
        ValidateRoles(request.Roles);
        await using var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token) : null;
        var user = await users.FindByIdAsync(id);
        if (user == null) return null;
        var old = await users.GetRolesAsync(user);
        if (user.IsActive && old.Contains(Roles.Administrator) &&
            (!request.IsActive || !request.Roles.Contains(Roles.Administrator)) &&
            !(await users.GetUsersInRoleAsync(Roles.Administrator)).Any(u => u.Id != id && u.IsActive))
            throw new BusinessRuleException("An active administrator is required.");

        user.DisplayName = request.DisplayName.Trim();
        user.IsActive = request.IsActive;
        user.UpdatedAt = Now;
        if (request.Unlock)
        {
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
        }
        var remove = old.Except(request.Roles).ToArray();
        var add = request.Roles.Except(old).ToArray();
        if (remove.Length > 0) RequireSuccess(await users.RemoveFromRolesAsync(user, remove));
        if (add.Length > 0) RequireSuccess(await users.AddToRolesAsync(user, add));
        RequireSuccess(await users.UpdateSecurityStampAsync(user));
        await RevokeAll(id, token);
        if (tx != null) await tx.CommitAsync(token);
        return await Profile(user);
    }

    public async Task ChangePasswordAsync(string id, string current, string replacement, CancellationToken token)
    {
        await using var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(token) : null;
        var user = await users.FindByIdAsync(id) ?? throw new BusinessRuleException("Unknown account.");
        user.UpdatedAt = Now;
        RequireSuccess(await users.ChangePasswordAsync(user, current, replacement));
        await RevokeAll(id, token);
        if (tx != null) await tx.CommitAsync(token);
    }

    private Task RevokeAll(string id, CancellationToken token)
    {
        var now = Now;
        return db.UserSessions.Where(s => s.UserId == id && s.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAt, now), token);
    }
}
