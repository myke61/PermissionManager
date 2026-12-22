namespace PermissionManager.Models;

// Auth
/// <summary>UserName or Email is filled depending on the login method (both in UserNameOrEmail mode).</summary>
public sealed record LoginRequest(string? UserName, string? Email, string Password);
public sealed record LoginResponse(
    string AccessToken,
    DateTime ExpiresAt,
    string UserName,
    string? RefreshToken = null,
    DateTime? RefreshTokenExpiresAt = null);

public sealed record RefreshRequest(string RefreshToken);

public sealed record ChangeOwnPasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>UserName or Email depending on the login method. Language: email language ("tr", "en").</summary>
public sealed record ForgotPasswordRequest(string? UserName, string? Email, string? Language);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

// Audit
public sealed record AuditLogDto(
    long Id,
    DateTime Timestamp,
    string Action,
    int? ActorUserId,
    string? ActorUserName,
    string? TargetType,
    string? TargetId,
    string? TargetName,
    string? Details,
    string? IpAddress);

public sealed record AuditPageDto(int Total, List<AuditLogDto> Items);

// Request logs
public sealed record RequestLogSummaryDto(
    long Id,
    DateTime Timestamp,
    string Method,
    string Path,
    string? QueryString,
    int StatusCode,
    int DurationMs,
    string? Endpoint,
    string? IpAddress,
    int? UserId,
    string? UserName,
    bool HasError);

public sealed record RequestLogPageDto(int Total, List<RequestLogSummaryDto> Items);
public sealed record MeResponse(int Id, string UserName, bool IsSuperAdmin, string SuperAdminRoleName, List<string> Roles, List<string> Permissions,
    string? SessionId = null);

// Users
public sealed record CreateUserRequest(
    string? UserName,
    string Password,
    string? Email,
    List<int>? RoleIds);

public sealed record UpdateUserRequest(string? Email, bool IsActive);
public sealed record ChangePasswordRequest(string NewPassword);
public sealed record SetRolesRequest(List<int> RoleIds);
public sealed record SetPermissionsRequest(List<string> PermissionKeys);

public sealed record RoleSummaryDto(int Id, string Name);

public sealed record UserDto(
    int Id,
    string UserName,
    string? Email,
    bool IsActive,
    DateTime CreatedAt,
    List<RoleSummaryDto> Roles,
    DateTime? LockoutEnd);

// Roles
public sealed record CreateRoleRequest(string Name, string? Description, List<string>? PermissionKeys);
public sealed record UpdateRoleRequest(string Name, string? Description);
public sealed record RoleDto(int Id, string Name, string? Description, List<string> Permissions, int UserCount);

// Permissions
public sealed record PermissionActionDto(
    int Id,
    string Key,
    string Action,
    string? HttpMethods,
    string? Route,
    bool IsStale,
    string? DisplayName = null,
    string? Description = null,
    int RoleCount = 0);

public sealed record PermissionControllerGroupDto(
    string? Area,
    string Controller,
    List<PermissionActionDto> Actions,
    string? DisplayName = null);

/// <summary>
/// Error response. Code is a stable key (e.g. "username_taken") that UIs translate into their own language.
/// Error is an English description.
/// </summary>
public sealed record ErrorResponse(string Error, IEnumerable<object>? Details = null, string? Code = null);
