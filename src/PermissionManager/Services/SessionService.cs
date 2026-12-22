using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Data;
using PermissionManager.Entities;

namespace PermissionManager.Services;

/// <summary>Summary of a session (a sign-in on a device).</summary>
public sealed record SessionDto(
    string Id,
    DateTime CreatedAt,
    DateTime LastSeenAt,
    DateTime ExpiresAt,
    string? IpAddress,
    string? DeviceName,
    string? UserAgent,
    bool IsCurrent);

/// <summary>Active sessions: listing and signing out.</summary>
public interface IPmSessionService
{
    /// <summary>The user's open sessions, most recently used first.</summary>
    Task<List<SessionDto>> ListAsync(int userId, string? currentSessionId = null, CancellationToken ct = default);

    /// <summary>Signs out one session: that device's tokens stop working right away. false if not found.</summary>
    Task<bool> RevokeAsync(int userId, string sessionId, CancellationToken ct = default);

    /// <summary>Signs out all of the user's sessions (except exceptSessionId if given). Returns how many were signed out.</summary>
    Task<int> RevokeAllAsync(int userId, string? exceptSessionId = null, CancellationToken ct = default);
}

/// <summary>Session service (IPmSessionService). Also used inside the package to open sessions.</summary>
public sealed class SessionService : IPmSessionService
{
    private readonly PermissionDbContext _db;
    private readonly IPermissionService _permissions;
    private readonly IHttpContextAccessor _http;

    public SessionService(PermissionDbContext db, IPermissionService permissions, IHttpContextAccessor http)
    {
        _db = db;
        _permissions = permissions;
        _http = http;
    }

    internal async Task<PmSession> CreateAsync(PmUser user, DateTime expiresAt, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        // Clean up old records: expired sessions or ones signed out more than a week ago
        var weekAgo = now.AddDays(-7);
        var stale = await _db.Sessions
            .Where(s => s.UserId == user.Id && (s.ExpiresAt < now || (s.RevokedAt != null && s.RevokedAt < weekAgo)))
            .ToListAsync(ct);
        _db.Sessions.RemoveRange(stale);

        var session = new PmSession
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            UserId = user.Id,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = expiresAt
        };
        Touch(session);
        _db.Sessions.Add(session);
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateUserAsync(user.Id, ct);
        return session;
    }

    /// <summary>Updates the IP, browser and last-seen time (doesn't save).</summary>
    internal void Touch(PmSession session)
    {
        session.LastSeenAt = DateTime.UtcNow;
        var http = _http.HttpContext;
        if (http is null) return;

        session.IpAddress = Truncate(http.Connection.RemoteIpAddress?.ToString(), 64);
        var agent = http.Request.Headers.UserAgent.ToString();
        if (!string.IsNullOrWhiteSpace(agent))
        {
            session.UserAgent = Truncate(agent, 512);
            session.DeviceName = DeviceNames.Describe(agent);
        }
    }

    public async Task<List<SessionDto>> ListAsync(int userId, string? currentSessionId = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var sessions = await _db.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(ct);

        return sessions
            .Select(s => new SessionDto(s.Id, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, s.IpAddress, s.DeviceName, s.UserAgent,
                s.Id == currentSessionId))
            .ToList();
    }

    public async Task<bool> RevokeAsync(int userId, string sessionId, CancellationToken ct = default)
    {
        var session = await _db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null, ct);
        if (session is null) return false;

        await RevokeEntitiesAsync(new[] { session }, ct);
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateUserAsync(userId, ct);
        return true;
    }

    public async Task<int> RevokeAllAsync(int userId, string? exceptSessionId = null, CancellationToken ct = default)
    {
        var sessions = await _db.Sessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != exceptSessionId)
            .ToListAsync(ct);
        await RevokeEntitiesAsync(sessions, ct);

        // Refresh tokens not tied to a session (left from an older package version) are revoked too
        string? keepHash = null;
        if (exceptSessionId is not null)
            keepHash = await _db.Sessions.Where(s => s.Id == exceptSessionId).Select(s => s.CurrentTokenHash).FirstOrDefaultAsync(ct);

        var now = DateTime.UtcNow;
        var tokens = await _db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var token in tokens.Where(t => t.TokenHash != keepHash))
            token.RevokedAt = now;

        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateUserAsync(userId, ct);
        return sessions.Count;
    }

    private async Task RevokeEntitiesAsync(IReadOnlyCollection<PmSession> sessions, CancellationToken ct)
    {
        if (sessions.Count == 0) return;

        var now = DateTime.UtcNow;
        var hashes = sessions.Where(s => s.CurrentTokenHash != null).Select(s => s.CurrentTokenHash!).ToList();
        foreach (var session in sessions)
            session.RevokedAt = now;

        if (hashes.Count > 0)
        {
            var tokens = await _db.RefreshTokens.Where(t => hashes.Contains(t.TokenHash) && t.RevokedAt == null).ToListAsync(ct);
            foreach (var token in tokens)
                token.RevokedAt = now;
        }
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}

/// <summary>Short device name from the User-Agent: "Chrome · macOS".</summary>
internal static class DeviceNames
{
    public static string? Describe(string userAgent)
    {
        var ua = userAgent;
        string? browser =
            Has(ua, "Edg/") ? "Edge" :
            Has(ua, "OPR/") || Has(ua, "Opera") ? "Opera" :
            Has(ua, "SamsungBrowser") ? "Samsung Internet" :
            Has(ua, "Firefox/") || Has(ua, "FxiOS") ? "Firefox" :
            Has(ua, "Chrome/") || Has(ua, "CriOS") ? "Chrome" :
            Has(ua, "Safari/") && Has(ua, "Version/") ? "Safari" :
            Has(ua, "PostmanRuntime") ? "Postman" :
            Has(ua, "curl/") ? "curl" :
            Has(ua, "okhttp") ? "Android app" :
            Has(ua, "CFNetwork") ? "iOS app" :
            null;

        string? os =
            Has(ua, "iPhone") ? "iPhone" :
            Has(ua, "iPad") ? "iPad" :
            Has(ua, "Android") ? "Android" :
            Has(ua, "Windows") ? "Windows" :
            Has(ua, "Mac OS X") || Has(ua, "Macintosh") ? "macOS" :
            Has(ua, "CrOS") ? "ChromeOS" :
            Has(ua, "Linux") ? "Linux" :
            null;

        if (browser is null && os is null)
        {
            var first = ua.Split(' ', 2)[0];
            return first.Length > 40 ? first[..40] : first;
        }
        return browser is not null && os is not null ? $"{browser} · {os}" : browser ?? os;
    }

    private static bool Has(string ua, string token) => ua.Contains(token, StringComparison.OrdinalIgnoreCase);
}
