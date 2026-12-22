using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PermissionManager.Data;
using PermissionManager.Entities;
using PermissionManager.Options;

namespace PermissionManager.Services;

/// <summary>SessionId: the session (Pm_Sessions) the token belongs to.</summary>
public sealed record IssuedRefreshToken(string Token, DateTime ExpiresAt, string? SessionId = null);

public interface IRefreshTokenService
{
    Task<IssuedRefreshToken> IssueAsync(int userId, CancellationToken ct = default);

    /// <summary>Issues a refresh token for a session; the session's previous token is revoked.</summary>
    Task<IssuedRefreshToken> IssueAsync(int userId, string? sessionId, CancellationToken ct = default);

    /// <summary>Renews the token (revokes it and issues a new one). null if invalid.</summary>
    Task<(PmUser User, IssuedRefreshToken Token)?> RotateAsync(string token, CancellationToken ct = default);

    Task RevokeAsync(string token, CancellationToken ct = default);

    /// <summary>Signs out all of the user's active sessions (password change, deactivation etc.).</summary>
    Task RevokeAllAsync(int userId, CancellationToken ct = default);
}

internal sealed class RefreshTokenService : IRefreshTokenService
{
    private readonly PermissionDbContext _db;
    private readonly PermissionManagerOptions _options;
    private readonly ILogger<RefreshTokenService> _logger;
    private readonly IPmAuditLog _audit;
    private readonly SessionService _sessions;

    public RefreshTokenService(PermissionDbContext db, PermissionManagerOptions options, ILogger<RefreshTokenService> logger, IPmAuditLog audit,
        SessionService sessions)
    {
        _audit = audit;
        _sessions = sessions;
        _db = db;
        _options = options;
        _logger = logger;
    }

    public Task<IssuedRefreshToken> IssueAsync(int userId, CancellationToken ct = default) => IssueAsync(userId, null, ct);

    public async Task<IssuedRefreshToken> IssueAsync(int userId, string? sessionId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        // Clean up the user's expired token records
        var expired = await _db.RefreshTokens.Where(t => t.UserId == userId && t.ExpiresAt < now).ToListAsync(ct);
        _db.RefreshTokens.RemoveRange(expired);

        var issued = Create(userId, now, out var entity);
        _db.RefreshTokens.Add(entity);

        if (sessionId is not null)
        {
            var session = await _db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            if (session is not null)
            {
                if (session.CurrentTokenHash is { } previous)
                {
                    var old = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == previous && t.RevokedAt == null, ct);
                    if (old is not null) old.RevokedAt = now;
                }
                session.CurrentTokenHash = entity.TokenHash;
                session.ExpiresAt = issued.ExpiresAt;
                issued = issued with { SessionId = session.Id };
            }
        }

        await _db.SaveChangesAsync(ct);
        return issued;
    }

    public async Task<(PmUser User, IssuedRefreshToken Token)?> RotateAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;

        var now = DateTime.UtcNow;
        var hash = Hash(token);
        var existing = await _db.RefreshTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (existing is null) return null;

        if (existing.RevokedAt is not null)
        {
            // A token that was already renewed was used again: it may be stolen. Sign out every session.
            if (existing.ReplacedByTokenHash is not null)
            {
                _logger.LogWarning(
                    "PermissionManager: a used refresh token was tried again for '{UserName}'; all sessions were signed out.",
                    existing.User.UserName);
                await RevokeAllAsync(existing.UserId, ct);
                await _audit.WriteAsync(AuditActions.TokenReuseDetected, "user", existing.UserId.ToString(), existing.User.UserName,
                    actorUserId: existing.UserId, actorUserName: existing.User.UserName, ct: ct);
            }
            return null;
        }

        if (existing.ExpiresAt <= now || !existing.User.IsActive)
            return null;

        // No refresh for a signed-out session
        var session = await _db.Sessions.FirstOrDefaultAsync(s => s.CurrentTokenHash == hash, ct);
        if (session is { RevokedAt: not null })
        {
            existing.RevokedAt = now;
            await _db.SaveChangesAsync(ct);
            return null;
        }

        var issued = Create(existing.UserId, now, out var entity);
        existing.RevokedAt = now;
        existing.ReplacedByTokenHash = entity.TokenHash;
        _db.RefreshTokens.Add(entity);

        if (session is null)
        {
            // Token left from an older package version: open a new session record
            session = await _sessions.CreateAsync(existing.User, issued.ExpiresAt, ct);
        }

        session.CurrentTokenHash = entity.TokenHash;
        session.ExpiresAt = issued.ExpiresAt;
        _sessions.Touch(session);
        await _db.SaveChangesAsync(ct);

        return (existing.User, issued with { SessionId = session.Id });
    }

    public async Task RevokeAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return;

        var hash = Hash(token);
        var existing = await _db.RefreshTokens.Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAt == null, ct);
        if (existing is null) return;

        existing.RevokedAt = DateTime.UtcNow;
        var session = await _db.Sessions.FirstOrDefaultAsync(s => s.CurrentTokenHash == hash && s.RevokedAt == null, ct);
        if (session is not null)
            await _sessions.RevokeAsync(session.UserId, session.Id, ct);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(AuditActions.Logout, "user", existing.UserId.ToString(), existing.User.UserName,
            actorUserId: existing.UserId, actorUserName: existing.User.UserName, ct: ct);
    }

    public Task RevokeAllAsync(int userId, CancellationToken ct = default) =>
        _sessions.RevokeAllAsync(userId, null, ct);

    private IssuedRefreshToken Create(int userId, DateTime now, out PmRefreshToken entity)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var expires = now.AddDays(_options.Jwt.RefreshTokenExpiryDays);

        entity = new PmRefreshToken
        {
            UserId = userId,
            TokenHash = Hash(token),
            CreatedAt = now,
            ExpiresAt = expires
        };
        return new IssuedRefreshToken(token, expires);
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
