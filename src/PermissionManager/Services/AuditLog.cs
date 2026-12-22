using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Entities;
using PermissionManager.Options;

namespace PermissionManager.Services;

/// <summary>Audit log action names. The UI translates them with the "audit.action.&lt;name&gt;" key.</summary>
public static class AuditActions
{
    public const string LoginSucceeded = "login_succeeded";
    public const string LoginFailed = "login_failed";
    public const string AccountLocked = "account_locked";
    public const string Logout = "logout";
    public const string TokenReuseDetected = "token_reuse_detected";
    public const string PasswordChanged = "password_changed";
    public const string PasswordResetRequested = "password_reset_requested";
    public const string PasswordResetCompleted = "password_reset_completed";
    public const string UserCreated = "user_created";
    public const string UserUpdated = "user_updated";
    public const string UserDeleted = "user_deleted";
    public const string UserRolesChanged = "user_roles_changed";
    public const string UserPasswordSetByAdmin = "user_password_set";
    public const string UserUnlocked = "user_unlocked";
    public const string RoleCreated = "role_created";
    public const string RoleUpdated = "role_updated";
    public const string RoleDeleted = "role_deleted";
    public const string RolePermissionsChanged = "role_permissions_changed";
    public const string SessionRevoked = "session_revoked";
    public const string SessionsRevoked = "sessions_revoked";
}

/// <summary>
/// Writes audit log entries. Inject it to record your own application's events too:
/// await audit.WriteAsync("order_cancelled", "order", id.ToString(), $"Order #{id}");
/// </summary>
public interface IPmAuditLog
{
    Task WriteAsync(
        string action,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        object? details = null,
        int? actorUserId = null,
        string? actorUserName = null,
        CancellationToken ct = default);
}

internal sealed class AuditLogWriter : IPmAuditLog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PermissionDbContext _db;
    private readonly PermissionManagerOptions _options;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<AuditLogWriter> _logger;

    public AuditLogWriter(PermissionDbContext db, PermissionManagerOptions options, IHttpContextAccessor http, ILogger<AuditLogWriter> logger)
    {
        _db = db;
        _options = options;
        _http = http;
        _logger = logger;
    }

    public async Task WriteAsync(
        string action,
        string? targetType = null,
        string? targetId = null,
        string? targetName = null,
        object? details = null,
        int? actorUserId = null,
        string? actorUserName = null,
        CancellationToken ct = default)
    {
        if (!_options.AuditLog.Enabled)
            return;

        var context = _http.HttpContext;
        var principal = context?.User;

        try
        {
            var entry = new PmAuditLog
            {
                Timestamp = DateTime.UtcNow,
                Action = Truncate(action, 64)!,
                ActorUserId = actorUserId ?? principal?.GetPmUserId(),
                ActorUserName = Truncate(actorUserName ?? principal?.FindFirst(PmClaimTypes.UserName)?.Value, 256),
                TargetType = Truncate(targetType, 32),
                TargetId = Truncate(targetId, 64),
                TargetName = Truncate(targetName, 256),
                Details = details is null ? null : Truncate(JsonSerializer.Serialize(details, Json), 4000),
                IpAddress = Truncate(context?.Connection.RemoteIpAddress?.ToString(), 64)
            };

            _db.AuditLogs.Add(entry);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Failing to write the audit log must not break the actual operation
            _logger.LogWarning(ex, "PermissionManager: couldn't write the audit log ({Action}).", action);
        }
    }

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}
