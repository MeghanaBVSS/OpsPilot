using System.ComponentModel.DataAnnotations;

namespace OpsPilot.Application.Security;

public static class Roles
{
    public const string Administrator = "Administrator";
    public const string IncidentManager = "IncidentManager";
    public const string Engineer = "Engineer";
    public const string Viewer = "Viewer";
    public static readonly IReadOnlyList<string> All = [Administrator, IncidentManager, Engineer, Viewer];
}

public interface ICurrentOperator
{
    string Id { get; }
    bool IsAdministrator { get; }
}

public record UserProfile(string Id, string Email, string DisplayName, bool IsActive,
    DateTime CreatedAt, DateTime UpdatedAt, IList<string> Roles, DateTimeOffset? LockoutEnd);

public sealed class CreateUser
{
    [Required, EmailAddress, MaxLength(256)] public required string Email { get; init; }
    [Required, MaxLength(100)] public required string DisplayName { get; init; }
    [Required, MaxLength(256)] public required string Password { get; init; }
    [Required, MinLength(1), MaxLength(4)] public required string[] Roles { get; init; }
}

public sealed class UpdateUser
{
    [Required, MaxLength(100)] public required string DisplayName { get; init; }
    [Required] public required bool IsActive { get; init; }
    [Required, MinLength(1), MaxLength(4)] public required string[] Roles { get; init; }
    public bool Unlock { get; init; }
}

public interface IAccounts
{
    Task<UserProfile?> FindAsync(string id);
    Task<List<UserProfile>> ListAsync(int offset, int limit, CancellationToken token);
    Task<UserProfile> CreateAsync(CreateUser request, CancellationToken token);
    Task<UserProfile?> UpdateAsync(string id, UpdateUser request, CancellationToken token);
    Task ChangePasswordAsync(string id, string current, string replacement, CancellationToken token);
}
