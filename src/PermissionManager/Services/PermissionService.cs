using Microsoft.EntityFrameworkCore;
using PermissionManager.Data;
using PermissionManager.Options;

namespace PermissionManager.Services;

public sealed record UserPermissionSet(
    int UserId,
    string UserName,
    bool IsActive,
    bool IsSuperAdmin,
    IReadOnlySet<string> Permissions,
    IReadOnlyList<string> Roles)
{
    /// <summary>The user's open sessions (not signed out, not expired). null: unknown (old cache entry).</summary>
    public IReadOnlySet<string>? ActiveSessionIds { get; init; }
}

public interface IPermissionService
{
    Task<UserPermissionSet?> GetPermissionSetAsync(int userId, CancellationToken ct = default);
    Task<bool> HasPermissionAsync(int userId, string permissionKey, CancellationToken ct = default);

    /// <summary>Called when users/roles/permissions change; invalidates the whole permission cache.</summary>
    Task InvalidateCacheAsync(CancellationToken ct = default);

    /// <summary>Invalidates one user's cache (session opened/closed etc.).</summary>
    Task InvalidateUserAsync(int userId, CancellationToken ct = default) => InvalidateCacheAsync(ct);
}

internal sealed class PermissionService : IPermissionService
{
    private readonly PermissionDbContext _db;
    private readonly IPermissionCache _cache;
    private readonly PermissionManagerOptions _options;

    public PermissionService(
        PermissionDbContext db,
        IPermissionCache cache,
        PermissionManagerOptions options)
    {
        _db = db;
        _cache = cache;
        _options = options;
    }

    public async Task<UserPermissionSet?> GetPermissionSetAsync(int userId, CancellationToken ct = default)
    {
        var cached = await _cache.GetAsync(userId, ct);
        if (cached is not null)
            return cached;

        var user = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.UserName, u.IsActive })
            .FirstOrDefaultAsync(ct);

        if (user is null)
            return null;

        var roles = await _db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.Role.Name)
            .ToListAsync(ct);

        var rolePermissions = await _db.RolePermissions.AsNoTracking()
            .Where(rp => rp.Role.UserRoles.Any(ur => ur.UserId == userId))
            .Select(rp => rp.Permission.Key)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        var sessions = await _db.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .Select(s => s.Id)
            .ToListAsync(ct);

        var set = new UserPermissionSet(
            user.Id,
            user.UserName,
            user.IsActive,
            roles.Contains(_options.SuperAdminRoleName, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(rolePermissions, StringComparer.OrdinalIgnoreCase),
            roles)
        {
            ActiveSessionIds = new HashSet<string>(sessions, StringComparer.Ordinal)
        };

        await _cache.SetAsync(set, ct);
        return set;
    }

    public async Task<bool> HasPermissionAsync(int userId, string permissionKey, CancellationToken ct = default)
    {
        var set = await GetPermissionSetAsync(userId, ct);
        return set is { IsActive: true } && (set.IsSuperAdmin || set.Permissions.Contains(permissionKey));
    }

    public Task InvalidateCacheAsync(CancellationToken ct = default) => _cache.InvalidateAllAsync(ct);

    public Task InvalidateUserAsync(int userId, CancellationToken ct = default) => _cache.InvalidateUserAsync(userId, ct);
}
