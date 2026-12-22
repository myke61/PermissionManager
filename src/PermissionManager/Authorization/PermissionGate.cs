using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.Services;

namespace PermissionManager.Authorization;

internal enum GateResult
{
    Allow,
    Challenge,
    Forbidden,
    SuperAdminOnly
}

/// <summary>Shared permission check for controllers and minimal APIs.</summary>
internal static class PermissionGate
{
    public static async Task<(GateResult Result, string? Key)> CheckAsync(
        HttpContext http, IEnumerable<object> metadata, Func<string?> keyFactory)
    {
        var items = metadata as IReadOnlyCollection<object> ?? metadata.ToList();

        if (items.OfType<IAllowAnonymous>().Any())
            return (GateResult.Allow, null);

        ClaimsPrincipal user = http.User;
        if (user.Identity?.IsAuthenticated != true)
            return (GateResult.Challenge, null);

        var userId = user.GetPmUserId();
        if (userId is null)
            return (GateResult.Forbidden, null);

        var permissions = http.RequestServices.GetRequiredService<IPermissionService>();
        var set = await permissions.GetPermissionSetAsync(userId.Value, http.RequestAborted);
        if (set is null || !set.IsActive)
            return (GateResult.Challenge, null);   // deleted or inactive user: reject even with a valid token

        // If the session was signed out (logout, "sign out session", password change) its tokens stop working right away.
        var sessionId = user.GetPmSessionId();
        if (sessionId is not null && set.ActiveSessionIds?.Contains(sessionId) != true)
        {
            // The cache may be stale (a session that was just opened): refresh from the database once
            await permissions.InvalidateUserAsync(userId.Value, http.RequestAborted);
            set = await permissions.GetPermissionSetAsync(userId.Value, http.RequestAborted);
            if (set is null || !set.IsActive || set.ActiveSessionIds?.Contains(sessionId) != true)
                return (GateResult.Challenge, null);
        }

        if (items.OfType<SuperAdminOnlyAttribute>().Any())
            return (set.IsSuperAdmin ? GateResult.Allow : GateResult.SuperAdminOnly, null);

        if (items.OfType<SkipPermissionCheckAttribute>().Any())
            return (GateResult.Allow, null);

        var key = keyFactory();
        if (key is null || set.IsSuperAdmin || set.Permissions.Contains(key))
            return (GateResult.Allow, key);

        return (GateResult.Forbidden, key);
    }

    public static object ForbiddenBody(string? permission) =>
        new { error = "forbidden", code = "forbidden", permission };

    public static object SuperAdminOnlyBody() =>
        new { error = "superadmin_only", code = "superadmin_only", permission = (string?)null };
}
