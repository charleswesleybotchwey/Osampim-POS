using Osampim.Shared.Domain;

namespace Osampim.Modules.Identity.Domain;

public sealed class User : AuditableEntity
{
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    /// <summary>Hashed 4–6 digit PIN for quick POS login. Null = PIN login disabled.</summary>
    public string? PinHash { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    /// <summary>Home branch. Null = all branches (HQ users).</summary>
    public Guid? BranchId { get; set; }
    /// <summary>Outlets this user may operate in. Empty = all outlets of the branch.</summary>
    public List<Guid> AllowedOutletIds { get; set; } = new();
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public string? PreferredLanguage { get; set; } = "en";

    public List<UserRole> Roles { get; set; } = new();
    public List<RefreshToken> RefreshTokens { get; set; } = new();

    public bool IsLocked(DateTimeOffset now) => LockedUntil is not null && LockedUntil > now;
}

public sealed class Role : AuditableEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Built-in roles cannot be deleted or renamed (their permissions can be edited).</summary>
    public bool IsSystem { get; set; }
    public List<string> Permissions { get; set; } = new();
    public List<UserRole> Users { get; set; } = new();
}

public sealed class UserRole
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
}

public sealed class RefreshToken : Entity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }
    public Guid? TerminalId { get; set; }
    public string? DeviceInfo { get; set; }
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

public sealed class LoginAudit
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string Username { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public bool Success { get; set; }
    public string Method { get; set; } = "password"; // password | pin | refresh
    public string? Reason { get; set; }
    public string? IpAddress { get; set; }
    public Guid? TerminalId { get; set; }
}
