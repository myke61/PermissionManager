using Microsoft.AspNetCore.RateLimiting;
using PermissionManager.RateLimiting;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Entities;
using PermissionManager.Models;
using PermissionManager.Options;
using PermissionManager.Security;
using PermissionManager.Services;

namespace PermissionManager.Controllers;

[ApiController]
[Route("api/pm/auth")]
public sealed class PmAuthController : ControllerBase
{
    private readonly PermissionDbContext _db;
    private readonly IPasswordHasher<PmUser> _hasher;
    private readonly ITokenService _tokens;
    private readonly IPermissionService _permissions;
    private readonly PermissionManagerOptions _options;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly IPmAuditLog _audit;
    private readonly ILogger<PmAuthController> _logger;
    private readonly IPmEmailProtector _emails;
    private readonly SessionService _sessions;

    public PmAuthController(
        PermissionDbContext db,
        IPasswordHasher<PmUser> hasher,
        ITokenService tokens,
        IPermissionService permissions,
        PermissionManagerOptions options,
        IRefreshTokenService refreshTokens,
        IPmAuditLog audit,
        ILogger<PmAuthController> logger,
        IPmEmailProtector emails,
        SessionService sessions)
    {
        _emails = emails;
        _sessions = sessions;
        _db = db;
        _hasher = hasher;
        _tokens = tokens;
        _permissions = permissions;
        _options = options;
        _refreshTokens = refreshTokens;
        _audit = audit;
        _logger = logger;
    }

    // =====================================================================
    // Sign-in / session
    // =====================================================================

    /// <summary>
    /// Sign in; returns a JWT. Uses the user name, the email or either one, depending on the login method chosen in Program.cs.
    /// </summary>
    [HttpPost("login")]
    [EnableRateLimiting(PmRateLimitPolicies.Auth)]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var invalid = _options.LoginWith switch
        {
            LoginIdentifier.Email => "Wrong email or password.",
            LoginIdentifier.UserNameOrEmail => "Wrong user name/email or password.",
            _ => "Wrong user name or password."
        };

        var identifier = GetIdentifier(request.UserName, request.Email);
        if (string.IsNullOrEmpty(identifier) || string.IsNullOrEmpty(request.Password))
            return Unauthorized(new ErrorResponse(invalid, Code: "invalid_credentials"));

        var user = await FindUserAsync(identifier, ct);
        if (user is null || !user.IsActive)
        {
            await _audit.WriteAsync(AuditActions.LoginFailed, "user", user?.Id.ToString(), user?.UserName ?? (identifier.Contains('@') ? _emails.ForLog(identifier) : identifier),
                new { reason = user is null ? "unknown_user" : "inactive" }, ct: ct);
            return Unauthorized(new ErrorResponse(invalid, Code: "invalid_credentials"));
        }

        var now = DateTime.UtcNow;
        var lockoutSettings = _options.Lockout;
        var lockout = await _db.UserLockouts.FirstOrDefaultAsync(l => l.UserId == user.Id, ct);

        if (lockoutSettings.Enabled && lockout?.LockoutEnd is { } lockedUntil && lockedUntil > now)
        {
            await _audit.WriteAsync(AuditActions.LoginFailed, "user", user.Id.ToString(), user.UserName, new { reason = "locked" }, ct: ct);
            return Locked(lockedUntil, now);
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            await _audit.WriteAsync(AuditActions.LoginFailed, "user", user.Id.ToString(), user.UserName, new { reason = "wrong_password" }, ct: ct);
            return await RegisterFailedAttemptAsync(user, lockout, now, new ErrorResponse(invalid, Code: "invalid_credentials"), ct);
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = _hasher.HashPassword(user, request.Password);

        // Successful sign-in: reset the failed attempt counter
        if (lockout is not null)
            _db.UserLockouts.Remove(lockout);

        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(AuditActions.LoginSucceeded, "user", user.Id.ToString(), user.UserName,
            actorUserId: user.Id, actorUserName: user.UserName, ct: ct);

        return await CreateLoginResponseAsync(user, ct);
    }

    /// <summary>
    /// Gets a new access token with the refresh token. The refresh token is renewed on every use (rotation);
    /// if an old one is used again, all of the user's sessions are signed out.
    /// </summary>
    [HttpPost("refresh")]
    [EnableRateLimiting(PmRateLimitPolicies.Auth)]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Refresh(RefreshRequest request, CancellationToken ct)
    {
        if (!_options.Jwt.EnableRefreshTokens)
            return NotFound();

        var rotated = await _refreshTokens.RotateAsync(request.RefreshToken, ct);
        if (rotated is null)
            return Unauthorized(new ErrorResponse("Your session has expired, please sign in again.", Code: "session_expired"));

        var (user, refreshToken) = rotated.Value;
        var access = _tokens.CreateToken(user, refreshToken.SessionId);
        return new LoginResponse(access.AccessToken, access.ExpiresAt, user.UserName, refreshToken.Token, refreshToken.ExpiresAt);
    }

    /// <summary>Sign out: revokes the refresh token. Can be called even if the access token has expired.</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await _refreshTokens.RevokeAsync(request.RefreshToken, ct);
        return NoContent();
    }

    /// <summary>Roles and permissions of the signed-in user (for showing/hiding menus and screens).</summary>
    [HttpGet("me")]
    [SkipPermissionCheck]
    public async Task<ActionResult<MeResponse>> Me(CancellationToken ct)
    {
        var userId = User.GetPmUserId();
        if (userId is null) return Unauthorized();

        var set = await _permissions.GetPermissionSetAsync(userId.Value, ct);
        if (set is null) return Unauthorized();

        return new MeResponse(
            set.UserId,
            set.UserName,
            set.IsSuperAdmin,
            _options.SuperAdminRoleName,
            set.Roles.ToList(),
            set.Permissions.OrderBy(p => p).ToList(),
            User.GetPmSessionId());
    }

    // =====================================================================
    // Passwords
    // =====================================================================

    /// <summary>
    /// The signed-in user changes their own password. Sessions on other devices are signed out;
    /// new tokens are returned for this session.
    /// </summary>
    [HttpPost("change-password")]
    [EnableRateLimiting(PmRateLimitPolicies.Auth)]
    [SkipPermissionCheck]
    public async Task<ActionResult<LoginResponse>> ChangePassword(ChangeOwnPasswordRequest request, CancellationToken ct)
    {
        var userId = User.GetPmUserId();
        if (userId is null) return Unauthorized();

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId.Value, ct);
        if (user is null || !user.IsActive) return Unauthorized();

        var check = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword ?? string.Empty);
        if (check == PasswordVerificationResult.Failed)
            return BadRequest(new ErrorResponse("The current password is wrong.", Code: "current_password_invalid"));

        var policyError = PasswordPolicy.Validate(request.NewPassword, _options.Password);
        if (policyError is not null)
            return BadRequest(policyError);

        user.PasswordHash = _hasher.HashPassword(user, request.NewPassword);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(AuditActions.PasswordChanged, "user", user.Id.ToString(), user.UserName, ct: ct);

        // Sessions on other devices are signed out; this session continues with new tokens.
        var currentSession = User.GetPmSessionId();
        if (currentSession is not null
            && await _db.Sessions.AnyAsync(s => s.Id == currentSession && s.UserId == user.Id && s.RevokedAt == null, ct))
        {
            await _sessions.RevokeAllAsync(user.Id, exceptSessionId: currentSession, ct);
            return await ContinueSessionAsync(user, currentSession, ct);
        }

        await _refreshTokens.RevokeAllAsync(user.Id, ct);
        return await CreateLoginResponseAsync(user, ct);
    }

    /// <summary>
    /// Forgot password: emails the user a one-time reset link.
    /// Always returns 204 so it doesn't reveal whether the account exists.
    /// </summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting(PmRateLimitPolicies.Auth)]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        var sender = HttpContext.RequestServices.GetService<IPmEmailSender>();
        if (!_options.PasswordReset.Enabled || sender is null)
            return NotFound(new ErrorResponse("Password reset is off or no email sender is configured.", Code: "password_reset_disabled"));

        var identifier = GetIdentifier(request.UserName, request.Email);
        if (string.IsNullOrEmpty(identifier))
            return NoContent();

        var user = await FindUserAsync(identifier, ct);
        if (user is null || !user.IsActive || string.IsNullOrEmpty(user.Email))
            return NoContent();

        var now = DateTime.UtcNow;

        // At most one email per minute to the same user
        if (await _db.PasswordResetTokens.AnyAsync(t => t.UserId == user.Id && t.CreatedAt > now.AddMinutes(-1), ct))
            return NoContent();

        // Invalidate old, unused links
        var previous = await _db.PasswordResetTokens.Where(t => t.UserId == user.Id && t.UsedAt == null).ToListAsync(ct);
        _db.PasswordResetTokens.RemoveRange(previous);

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var lifetime = _options.PasswordReset.TokenLifetime;
        _db.PasswordResetTokens.Add(new PmPasswordResetToken
        {
            UserId = user.Id,
            TokenHash = Hash(token),
            CreatedAt = now,
            ExpiresAt = now.Add(lifetime)
        });
        await _db.SaveChangesAsync(ct);

        var language = string.IsNullOrWhiteSpace(request.Language) ? _options.PasswordReset.DefaultLanguage : request.Language;
        var toAddress = _emails.Unprotect(user.Email)!;
        var message = PasswordResetEmail.Build(
            language, toAddress, user.UserName, BuildResetLink(token),
            Math.Max(1, (int)Math.Round(lifetime.TotalMinutes)), _options.PasswordReset.AppName);

        var sent = true;
        try
        {
            await sender.SendAsync(message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sent = false;
            _logger.LogError(ex, "PermissionManager: the password reset email couldn't be sent ({Email}).", _emails.ForLog(toAddress));
        }

        await _audit.WriteAsync(AuditActions.PasswordResetRequested, "user", user.Id.ToString(), user.UserName,
            new { sent }, actorUserId: user.Id, actorUserName: user.UserName, ct: ct);
        return NoContent();
    }

    /// <summary>Sets a new password with the token from the email. All sessions are signed out and the lock is removed.</summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting(PmRateLimitPolicies.Auth)]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        var invalid = new ErrorResponse("The reset link is invalid or has expired.", Code: "reset_token_invalid");
        if (string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(invalid);

        var now = DateTime.UtcNow;
        var hash = Hash(request.Token);
        var reset = await _db.PasswordResetTokens.Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (reset is null || reset.UsedAt is not null || reset.ExpiresAt <= now || !reset.User.IsActive)
            return BadRequest(invalid);

        var policyError = PasswordPolicy.Validate(request.NewPassword, _options.Password);
        if (policyError is not null)
            return BadRequest(policyError);

        var user = reset.User;
        user.PasswordHash = _hasher.HashPassword(user, request.NewPassword);
        reset.UsedAt = now;

        var others = await _db.PasswordResetTokens.Where(t => t.UserId == user.Id && t.Id != reset.Id).ToListAsync(ct);
        _db.PasswordResetTokens.RemoveRange(others);

        var lockout = await _db.UserLockouts.FirstOrDefaultAsync(l => l.UserId == user.Id, ct);
        if (lockout is not null)
            _db.UserLockouts.Remove(lockout);

        await _db.SaveChangesAsync(ct);
        await _refreshTokens.RevokeAllAsync(user.Id, ct);
        await _audit.WriteAsync(AuditActions.PasswordResetCompleted, "user", user.Id.ToString(), user.UserName,
            actorUserId: user.Id, actorUserName: user.UserName, ct: ct);

        return NoContent();
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private string? GetIdentifier(string? userName, string? email) =>
        (_options.LoginWith == LoginIdentifier.UserName ? userName : email ?? userName)?.Trim();

    private async Task<PmUser?> FindUserAsync(string identifier, CancellationToken ct)
    {
        var email = EmailHelper.Normalize(identifier);
        return _options.LoginWith switch
        {
            LoginIdentifier.Email =>
                email is null ? null : await _emails.WhereEmail(_db.Users, email).FirstOrDefaultAsync(ct),
            LoginIdentifier.UserNameOrEmail =>
                await _db.Users.FirstOrDefaultAsync(u => u.UserName == identifier, ct)
                ?? (email is null ? null : await _emails.WhereEmail(_db.Users, email).FirstOrDefaultAsync(ct)),
            _ =>
                await _db.Users.FirstOrDefaultAsync(u => u.UserName == identifier, ct)
        };
    }

    private string BuildResetLink(string token)
    {
        var custom = _options.PasswordReset.ResetUrl;
        if (!string.IsNullOrWhiteSpace(custom))
            return custom + (custom.Contains('?') ? "&" : "?") + "token=" + Uri.EscapeDataString(token);

        var request = HttpContext.Request;
        return $"{request.Scheme}://{request.Host}{request.PathBase}{_options.AdminUiPath.TrimEnd('/')}?reset={Uri.EscapeDataString(token)}";
    }

    /// <summary>Opens a new session: access token (with sid) + refresh token.</summary>
    private async Task<LoginResponse> CreateLoginResponseAsync(PmUser user, CancellationToken ct)
    {
        var jwt = _options.Jwt;
        var sessionExpires = jwt.EnableRefreshTokens
            ? DateTime.UtcNow.AddDays(jwt.RefreshTokenExpiryDays)
            : DateTime.UtcNow.AddMinutes(jwt.ExpiryMinutes);
        var session = await _sessions.CreateAsync(user, sessionExpires, ct);
        return await ContinueSessionAsync(user, session.Id, ct);
    }

    /// <summary>New tokens for an existing session (its old refresh token is revoked).</summary>
    private async Task<LoginResponse> ContinueSessionAsync(PmUser user, string sessionId, CancellationToken ct)
    {
        var access = _tokens.CreateToken(user, sessionId);
        if (!_options.Jwt.EnableRefreshTokens)
            return new LoginResponse(access.AccessToken, access.ExpiresAt, user.UserName);

        var refresh = await _refreshTokens.IssueAsync(user.Id, sessionId, ct);
        return new LoginResponse(access.AccessToken, access.ExpiresAt, user.UserName, refresh.Token, refresh.ExpiresAt);
    }

    /// <summary>Wrong password: the counter goes up and the account is locked when the limit is reached.</summary>
    private async Task<ActionResult> RegisterFailedAttemptAsync(PmUser user, PmUserLockout? lockout, DateTime now, ErrorResponse error, CancellationToken ct)
    {
        var settings = _options.Lockout;
        if (!settings.Enabled)
            return Unauthorized(error);

        if (lockout is null)
        {
            lockout = new PmUserLockout { UserId = user.Id };
            _db.UserLockouts.Add(lockout);
        }

        lockout.FailedAttempts++;
        if (lockout.FailedAttempts >= settings.MaxFailedAttempts)
        {
            lockout.FailedAttempts = 0;
            lockout.LockoutEnd = now.Add(settings.Duration);
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync(AuditActions.AccountLocked, "user", user.Id.ToString(), user.UserName,
                new { until = lockout.LockoutEnd }, ct: ct);
            return Locked(lockout.LockoutEnd.Value, now);
        }

        await _db.SaveChangesAsync(ct);
        return Unauthorized(error);
    }

    private ObjectResult Locked(DateTime lockedUntil, DateTime now)
    {
        var seconds = (int)Math.Ceiling((lockedUntil - now).TotalSeconds);
        var minutes = (int)Math.Ceiling(seconds / 60.0);
        Response.Headers.RetryAfter = seconds.ToString();
        return StatusCode(StatusCodes.Status429TooManyRequests, new
        {
            error = $"Too many failed attempts. The account is locked; try again in {minutes} minute(s).",
            code = "account_locked",
            details = new object[] { minutes },
            lockedUntil
        });
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
