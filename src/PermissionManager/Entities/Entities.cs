namespace PermissionManager.Entities;

public class PmUser
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<PmUserRole> UserRoles { get; set; } = new List<PmUserRole>();
    public ICollection<PmRefreshToken> RefreshTokens { get; set; } = new List<PmRefreshToken>();
    public PmUserLockout? Lockout { get; set; }
    public ICollection<PmSession> Sessions { get; set; } = new List<PmSession>();
}

/// <summary>
/// Session: a sign-in on a device. The session continues each time the refresh token is renewed (CurrentTokenHash is updated).
/// The "sid" claim in access tokens points to the session; when the session is signed out, that device's tokens stop working right away.
/// </summary>
public class PmSession
{
    public string Id { get; set; } = string.Empty;
    public int UserId { get; set; }
    public PmUser User { get; set; } = null!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? DeviceName { get; set; }

    /// <summary>SHA-256 digest of the session's current refresh token.</summary>
    public string? CurrentTokenHash { get; set; }
}

/// <summary>Refresh token. Only its SHA-256 digest is stored, not the token itself.</summary>
public class PmRefreshToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public PmUser User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    /// <summary>When revoked by a refresh, the digest of the token issued in its place (for reuse detection).</summary>
    public string? ReplacedByTokenHash { get; set; }
}

/// <summary>Password reset link. Only the SHA-256 digest of the token is stored.</summary>
public class PmPasswordResetToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public PmUser User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>Audit log entry. Kept even if the user is deleted (no foreign key).</summary>
public class PmAuditLog
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string Action { get; set; } = string.Empty;
    public int? ActorUserId { get; set; }
    public string? ActorUserName { get; set; }
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public string? TargetName { get; set; }

    /// <summary>JSON details (e.g. roles added/removed).</summary>
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}

/// <summary>Failed sign-in counter and lock time. Kept in a separate table so the Users table doesn't change.</summary>
public class PmUserLockout
{
    public int UserId { get; set; }
    public PmUser User { get; set; } = null!;
    public int FailedAttempts { get; set; }
    public DateTime? LockoutEnd { get; set; }
}

public class PmRole
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    public ICollection<PmUserRole> UserRoles { get; set; } = new List<PmUserRole>();
    public ICollection<PmRolePermission> RolePermissions { get; set; } = new List<PmRolePermission>();
}

/// <summary>
/// A controller action of the application. Key format: "Controller.Action" or "Area.Controller.Action".
/// Discovered automatically when the application starts.
/// </summary>
public class PmPermission
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string? Area { get; set; }
    public string Controller { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? HttpMethods { get; set; }
    public string? Route { get; set; }
}

public class PmUserRole
{
    public int UserId { get; set; }
    public PmUser User { get; set; } = null!;
    public int RoleId { get; set; }
    public PmRole Role { get; set; } = null!;
}

public class PmRolePermission
{
    public int RoleId { get; set; }
    public PmRole Role { get; set; } = null!;
    public int PermissionId { get; set; }
    public PmPermission Permission { get; set; } = null!;
}

