using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Security;
using OpsPilot.Infrastructure.Persistence;
using OpsPilot.Infrastructure.Security;

namespace OpsPilot.API.Security;

public sealed class IdentityBootstrap(IServiceScopeFactory factory, IConfiguration configuration) : IHostedService
{
    public async Task StartAsync(CancellationToken token)
    {
        await using var scope = factory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OpsPilotDbContext>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        var users = services.GetRequiredService<UserManager<OperatorUser>>();
        await using var tx = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token) : null;
        foreach (var role in Roles.All)
            if (!await roles.RoleExistsAsync(role))
                Accounts.RequireSuccess(await roles.CreateAsync(new IdentityRole(role)));

        var email = configuration["Security:AdminEmail"];
        var password = configuration["Security:AdminPassword"];
        if (!string.IsNullOrWhiteSpace(email) || !string.IsNullOrWhiteSpace(password))
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException("Set both bootstrap credentials or neither.");
            if ((await users.GetUsersInRoleAsync(Roles.Administrator)).Count == 0)
            {
                // Never promote an existing account or reset its password on startup.
                var profile = await services.GetRequiredService<IAccounts>().CreateAsync(new CreateUser
                {
                    DisplayName = "Initial administrator", Email = email,
                    Password = password, Roles = [Roles.Administrator]
                }, token);
                db.SecurityAuditEvents.Add(new()
                {
                    Action = "Identity.Bootstrap", ResourceId = Guid.Parse(profile.Id),
                    CreatedAt = DateTime.UtcNow, TraceId = Guid.NewGuid().ToString("N"), StatusCode = 201
                });
                await db.SaveChangesAsync(token);
            }
        }
        if (tx != null) await tx.CommitAsync(token);
    }

    public Task StopAsync(CancellationToken token) => Task.CompletedTask;
}
