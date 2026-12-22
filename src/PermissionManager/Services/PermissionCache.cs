using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using PermissionManager.Options;

namespace PermissionManager.Services;

public enum PermissionCacheMode
{
    /// <summary>The application's own memory (ideal for a single server, default).</summary>
    Memory,

    /// <summary>Redis (for several servers/instances). The package creates its own Redis connection.</summary>
    Redis,

    /// <summary>Any IDistributedCache registered in the application (SQL Server cache, NCache etc.).</summary>
    Distributed
}

/// <summary>Cache of user permissions.</summary>
public interface IPermissionCache
{
    Task<UserPermissionSet?> GetAsync(int userId, CancellationToken ct = default);
    Task SetAsync(UserPermissionSet set, CancellationToken ct = default);

    /// <summary>Invalidates the cached permissions of all users.</summary>
    Task InvalidateAllAsync(CancellationToken ct = default);

    /// <summary>Removes one user's cache entry. Default: invalidates everything.</summary>
    Task InvalidateUserAsync(int userId, CancellationToken ct = default) => InvalidateAllAsync(ct);
}

/// <summary>IMemoryCache based cache. Invalidation: a version number in the key is incremented.</summary>
internal sealed class MemoryPermissionCache : IPermissionCache
{
    private readonly IMemoryCache _cache;
    private readonly PermissionManagerOptions _options;
    private long _version;

    public MemoryPermissionCache(IMemoryCache cache, PermissionManagerOptions options)
    {
        _cache = cache;
        _options = options;
    }

    private string Key(int userId) => $"pm:perm:{Interlocked.Read(ref _version)}:{userId}";

    public Task<UserPermissionSet?> GetAsync(int userId, CancellationToken ct = default) =>
        Task.FromResult(_cache.TryGetValue(Key(userId), out UserPermissionSet? set) ? set : null);

    public Task SetAsync(UserPermissionSet set, CancellationToken ct = default)
    {
        _cache.Set(Key(set.UserId), set, _options.PermissionCacheDuration);
        return Task.CompletedTask;
    }

    public Task InvalidateAllAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _version);
        return Task.CompletedTask;
    }

    public Task InvalidateUserAsync(int userId, CancellationToken ct = default)
    {
        _cache.Remove(Key(userId));
        return Task.CompletedTask;
    }
}

/// <summary>
/// IDistributedCache (Redis etc.) based cache. The version key is kept in the cache too,
/// so a permission change on one server reaches every server immediately.
/// If the cache is unreachable, requests are served from the database.
/// </summary>
internal sealed class DistributedPermissionCache : IPermissionCache, IDisposable
{
    private const string VersionKey = "pm:version";

    private readonly IDistributedCache _cache;
    private readonly PermissionManagerOptions _options;
    private readonly ILogger<DistributedPermissionCache> _logger;
    private readonly bool _ownsCache;

    public DistributedPermissionCache(
        IDistributedCache cache,
        PermissionManagerOptions options,
        ILogger<DistributedPermissionCache> logger,
        bool ownsCache = false)
    {
        _cache = cache;
        _options = options;
        _logger = logger;
        _ownsCache = ownsCache;
    }

    private async Task<string> GetVersionAsync(CancellationToken ct) =>
        await _cache.GetStringAsync(VersionKey, ct) ?? "0";

    public async Task<UserPermissionSet?> GetAsync(int userId, CancellationToken ct = default)
    {
        try
        {
            var version = await GetVersionAsync(ct);
            var json = await _cache.GetStringAsync($"pm:perm:{version}:{userId}", ct);
            if (json is null) return null;

            var c = JsonSerializer.Deserialize<CachedSet>(json);
            return c is null
                ? null
                : new UserPermissionSet(
                    c.UserId, c.UserName, c.IsActive, c.IsSuperAdmin,
                    new HashSet<string>(c.Permissions, StringComparer.OrdinalIgnoreCase),
                    c.Roles)
                {
                    ActiveSessionIds = c.SessionIds is null ? null : new HashSet<string>(c.SessionIds, StringComparer.Ordinal)
                };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "PermissionManager: couldn't read the permission cache, using the database.");
            return null;
        }
    }

    public async Task SetAsync(UserPermissionSet set, CancellationToken ct = default)
    {
        try
        {
            var version = await GetVersionAsync(ct);
            var json = JsonSerializer.Serialize(new CachedSet(
                set.UserId, set.UserName, set.IsActive, set.IsSuperAdmin,
                set.Permissions.ToArray(), set.Roles.ToArray(), set.ActiveSessionIds?.ToArray()));

            await _cache.SetStringAsync($"pm:perm:{version}:{set.UserId}", json,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = _options.PermissionCacheDuration }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "PermissionManager: couldn't write to the permission cache.");
        }
    }

    public async Task InvalidateAllAsync(CancellationToken ct = default)
    {
        try
        {
            await _cache.SetStringAsync(VersionKey, Guid.NewGuid().ToString("N"), new DistributedCacheEntryOptions(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex,
                "PermissionManager: couldn't invalidate the permission cache. Changes will apply within {Duration}.",
                _options.PermissionCacheDuration);
        }
    }

    public async Task InvalidateUserAsync(int userId, CancellationToken ct = default)
    {
        try
        {
            var version = await GetVersionAsync(ct);
            await _cache.RemoveAsync($"pm:perm:{version}:{userId}", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "PermissionManager: couldn't remove the user's cache entry; invalidating the whole cache.");
            await InvalidateAllAsync(ct);
        }
    }

    public void Dispose()
    {
        if (_ownsCache && _cache is IDisposable d) d.Dispose();
    }

    private sealed record CachedSet(
        int UserId, string UserName, bool IsActive, bool IsSuperAdmin, string[] Permissions, string[] Roles, string[]? SessionIds = null);
}
