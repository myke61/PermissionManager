using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Entities;
using PermissionManager.Models;
using PermissionManager.Options;
using PermissionManager.Security;
using PermissionManager.Services;

namespace PermissionManager.Controllers;

[ApiController]
[Route("api/pm/users")]
[SuperAdminOnly]
public sealed class PmUsersController : ControllerBase
{
    private readonly PermissionDbContext _db;
    private readonly IPasswordHasher<PmUser> _hasher;
    private readonly IPermissionService _permissions;
    private readonly PermissionManagerOptions _options;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly IPmAuditLog _audit;
    private readonly IPmEmailProtector _emails;
    private readonly IPmSessionService _sessions;

    public PmUsersController(
        PermissionDbContext db,
        IPasswordHasher<PmUser> hasher,
        IPermissionService permissions,
        PermissionManagerOptions options,
        IRefreshTokenService refreshTokens,
        IPmAuditLog audit,
        IPmEmailProtector emails,
        IPmSessionService sessions)
    {
        _sessions = sessions;
        _audit = audit;
        _emails = emails;
        _db = db;
        _hasher = hasher;
        _permissions = permissions;
        _options = options;
        _refreshTokens = refreshTokens;
    }

    [HttpGet]
    public async Task<ActionResult<List<UserDto>>> GetAll(CancellationToken ct) =>
        (await Project(_db.Users.AsNoTracking().OrderBy(u => u.Id)).ToListAsync(ct)).Select(Readable).ToList();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<UserDto>> GetById(int id, CancellationToken ct)
    {
        var user = await Project(_db.Users.AsNoTracking().Where(u => u.Id == id)).FirstOrDefaultAsync(ct);
        if (user is null) return NotFound();
        return Readable(user);
    }

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest request, CancellationToken ct)
    {
        var email = EmailHelper.Normalize(request.Email);
        var emailError = ValidateEmail(email);
        if (emailError is not null)
            return BadRequest(emailError);

        // With email login the user name can be left empty; the email becomes the user name.
        var userName = request.UserName?.Trim() ?? string.Empty;
        if (userName.Length == 0 && email is not null && _options.LoginWith != LoginIdentifier.UserName)
            userName = email;
        if (userName.Length == 0)
            return BadRequest(new ErrorResponse("User name can't be empty.", Code: "username_required"));

        var passwordError = ValidatePassword(request.Password);
        if (passwordError is not null)
            return BadRequest(passwordError);

        if (await _db.Users.AnyAsync(u => u.UserName == userName, ct))
            return Conflict(new ErrorResponse($"The user name '{userName}' is already taken.", Code: "username_taken"));

        var conflict = await FindIdentityConflictAsync(userName, email, null, ct);
        if (conflict is not null)
            return Conflict(conflict);

        var roleIds = request.RoleIds?.Distinct().ToList() ?? new List<int>();
        var missingRoles = await _db.FindMissingRoleIdsAsync(roleIds, ct);
        if (missingRoles.Count > 0)
            return BadRequest(new ErrorResponse("Role(s) not found.", missingRoles.Cast<object>(), "roles_not_found"));

        if (await GetSuperAdminRoleIdAsync(ct) is int superAdminRoleId && roleIds.Contains(superAdminRoleId))
            return BadRequest(new ErrorResponse("The SuperAdmin role can't be given to another user.", Code: "superadmin_role_not_assignable"));

        var user = new PmUser
        {
            UserName = userName,
            Email = _emails.Protect(email),
            IsActive = true
        };
        user.PasswordHash = _hasher.HashPassword(user, request.Password);
        foreach (var roleId in roleIds)
            user.UserRoles.Add(new PmUserRole { RoleId = roleId });

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);

        var dto = Readable(await Project(_db.Users.AsNoTracking().Where(u => u.Id == user.Id)).FirstAsync(ct));
        await _audit.WriteAsync(AuditActions.UserCreated, "user", user.Id.ToString(), user.UserName,
            new { email = _emails.ForLog(email), roles = dto.Roles.Select(r => r.Name).ToList() }, ct: ct);
        return CreatedAtAction(nameof(GetById), new { id = user.Id }, dto);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UpdateUserRequest request, CancellationToken ct)
    {
        var user = await _db.Users.FindAsync(new object[] { id }, ct);
        if (user is null) return NotFound();

        if (id == User.GetPmUserId() && !request.IsActive)
            return BadRequest(new ErrorResponse("You can't deactivate your own account.", Code: "cannot_deactivate_self"));

        var email = EmailHelper.Normalize(request.Email);
        var emailError = ValidateEmail(email);
        if (emailError is not null)
            return BadRequest(emailError);

        var conflict = await FindIdentityConflictAsync(user.UserName, email, id, ct);
        if (conflict is not null)
            return Conflict(conflict);

        var changes = new Dictionary<string, object?>();
        var currentEmail = _emails.Unprotect(user.Email);
        var emailChanged = !string.Equals(currentEmail, email, StringComparison.Ordinal);
        if (emailChanged)
            changes["email"] = new { from = _emails.ForLog(currentEmail), to = _emails.ForLog(email) };
        if (user.IsActive != request.IsActive)
            changes["isActive"] = new { from = user.IsActive, to = request.IsActive };

        if (emailChanged || (email is not null && _emails.IsEnabled != _emails.IsProtected(user.Email)))
            user.Email = _emails.Protect(email);
        user.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);

        if (changes.Count > 0)
            await _audit.WriteAsync(AuditActions.UserUpdated, "user", user.Id.ToString(), user.UserName, changes, ct: ct);

        // Sign out the open sessions of a deactivated user
        if (!request.IsActive)
            await _refreshTokens.RevokeAllAsync(id, ct);

        return NoContent();
    }

    [HttpPut("{id:int}/password")]
    public async Task<IActionResult> ChangePassword(int id, ChangePasswordRequest request, CancellationToken ct)
    {
        var user = await _db.Users.FindAsync(new object[] { id }, ct);
        if (user is null) return NotFound();

        var passwordError = ValidatePassword(request.NewPassword);
        if (passwordError is not null)
            return BadRequest(passwordError);

        user.PasswordHash = _hasher.HashPassword(user, request.NewPassword);

        // New password: remove the lock and sign out other devices
        var lockout = await _db.UserLockouts.FirstOrDefaultAsync(l => l.UserId == id, ct);
        if (lockout is not null)
            _db.UserLockouts.Remove(lockout);

        await _db.SaveChangesAsync(ct);
        await _refreshTokens.RevokeAllAsync(id, ct);
        await _audit.WriteAsync(AuditActions.UserPasswordSetByAdmin, "user", user.Id.ToString(), user.UserName, ct: ct);
        return NoContent();
    }

    /// <summary>Unlocks an account that was locked after failed attempts.</summary>
    [HttpPost("{id:int}/unlock")]
    public async Task<IActionResult> Unlock(int id, CancellationToken ct)
    {
        var target = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (target is null) return NotFound();

        var lockout = await _db.UserLockouts.FirstOrDefaultAsync(l => l.UserId == id, ct);
        if (lockout is not null)
        {
            _db.UserLockouts.Remove(lockout);
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync(AuditActions.UserUnlocked, "user", id.ToString(), target.UserName, ct: ct);
        }

        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (id == User.GetPmUserId())
            return BadRequest(new ErrorResponse("You can't delete your own account.", Code: "cannot_delete_self"));

        var user = await _db.Users.FindAsync(new object[] { id }, ct);
        if (user is null) return NotFound();

        _db.Users.Remove(user);
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);
        await _audit.WriteAsync(AuditActions.UserDeleted, "user", id.ToString(), user.UserName, new { email = _emails.ForLog(_emails.Unprotect(user.Email)) }, ct: ct);
        return NoContent();
    }

    /// <summary>Replaces the user's roles with the given list.</summary>
    [HttpPut("{id:int}/roles")]
    public async Task<IActionResult> SetRoles(int id, SetRolesRequest request, CancellationToken ct)
    {
        if (!await _db.Users.AnyAsync(u => u.Id == id, ct)) return NotFound();

        var target = (request.RoleIds ?? new List<int>()).Distinct().ToList();
        var missing = await _db.FindMissingRoleIdsAsync(target, ct);
        if (missing.Count > 0)
            return BadRequest(new ErrorResponse("Role(s) not found.", missing.Cast<object>(), "roles_not_found"));

        if (await GetSuperAdminRoleIdAsync(ct) is int sid)
        {
            var hasNow = await _db.UserRoles.AnyAsync(ur => ur.UserId == id && ur.RoleId == sid, ct);

            // There is a single SuperAdmin: the role can't be given to another user
            if (!hasNow && target.Contains(sid))
                return BadRequest(new ErrorResponse("The SuperAdmin role can't be given to another user.", Code: "superadmin_role_not_assignable"));

            if (hasNow && !target.Contains(sid) && id == User.GetPmUserId())
                return BadRequest(new ErrorResponse("You can't remove your own SuperAdmin role.", Code: "cannot_remove_own_superadmin"));
        }

        var current = await _db.UserRoles.Where(ur => ur.UserId == id).ToListAsync(ct);
        var removedIds = current.Where(c => !target.Contains(c.RoleId)).Select(c => c.RoleId).ToList();
        var addedIds = target.Where(t => current.All(c => c.RoleId != t)).ToList();

        _db.UserRoles.RemoveRange(current.Where(c => !target.Contains(c.RoleId)));
        foreach (var roleId in addedIds)
            _db.UserRoles.Add(new PmUserRole { UserId = id, RoleId = roleId });

        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);

        if (addedIds.Count > 0 || removedIds.Count > 0)
        {
            var changedIds = addedIds.Concat(removedIds).ToList();
            var names = await _db.Roles.Where(r => changedIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
            var userName = await _db.Users.Where(u => u.Id == id).Select(u => u.UserName).FirstAsync(ct);
            await _audit.WriteAsync(AuditActions.UserRolesChanged, "user", id.ToString(), userName, new
            {
                added = addedIds.Select(r => names.GetValueOrDefault(r, r.ToString())).ToList(),
                removed = removedIds.Select(r => names.GetValueOrDefault(r, r.ToString())).ToList()
            }, ct: ct);
        }

        return NoContent();
    }

    private Task<int?> GetSuperAdminRoleIdAsync(CancellationToken ct) =>
        _db.Roles
            .Where(r => r.Name == _options.SuperAdminRoleName)
            .Select(r => (int?)r.Id)
            .FirstOrDefaultAsync(ct);

    private ErrorResponse? ValidateEmail(string? email)
    {
        if (email is null)
            return _options.LoginWith == LoginIdentifier.Email
                ? new ErrorResponse("Email is required because users sign in with email.", Code: "email_required")
                : null;

        if (!EmailHelper.IsValid(email))
            return new ErrorResponse("Enter a valid email address.", Code: "email_invalid");

        return _emails.IsEnabled && email.Length > PmEmailProtector.MaxEncryptableLength
            ? new ErrorResponse($"An email can be at most {PmEmailProtector.MaxEncryptableLength} characters.",
                new List<string> { PmEmailProtector.MaxEncryptableLength.ToString() }, Code: "email_too_long")
            : null;
    }

    /// <summary>Emails must be unique; in UserNameOrEmail mode a user name must not clash with an email either.</summary>
    private async Task<ErrorResponse?> FindIdentityConflictAsync(string userName, string? email, int? excludeId, CancellationToken ct)
    {
        var exclude = excludeId ?? 0;

        if (email is not null && await _emails.WhereEmail(_db.Users.Where(u => u.Id != exclude), email).AnyAsync(ct))
            return new ErrorResponse("This email is already used by another user.", Code: "email_taken");

        if (_options.LoginWith == LoginIdentifier.UserNameOrEmail)
        {
            if (email is not null && await _db.Users.AnyAsync(u => u.Id != exclude && u.UserName == email, ct))
                return new ErrorResponse($"'{email}' is already another user's user name.", Code: "identity_conflict");

            var userNameLower = userName.ToLowerInvariant();
            if (await _emails.WhereEmail(_db.Users.Where(u => u.Id != exclude), userNameLower).AnyAsync(ct))
                return new ErrorResponse($"'{userName}' is already another user's email.", Code: "identity_conflict");
        }

        return null;
    }

    private ErrorResponse? ValidatePassword(string? password) =>
        PasswordPolicy.Validate(password, _options.Password);

    // =====================================================================
    // Sessions (SuperAdmin)
    // =====================================================================

    /// <summary>The user's open sessions (devices).</summary>
    [HttpGet("{id:int}/sessions")]
    public async Task<ActionResult<List<SessionDto>>> Sessions(int id, CancellationToken ct)
    {
        if (!await _db.Users.AnyAsync(u => u.Id == id, ct)) return NotFound();
        var current = id == User.GetPmUserId() ? User.GetPmSessionId() : null;
        return await _sessions.ListAsync(id, current, ct);
    }

    /// <summary>Signs out one of the user's sessions (that device is signed out right away).</summary>
    [HttpDelete("{id:int}/sessions/{sessionId}")]
    public async Task<IActionResult> RevokeSession(int id, string sessionId, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();
        if (!await _sessions.RevokeAsync(id, sessionId, ct))
            return NotFound(new ErrorResponse("Session not found.", Code: "session_not_found"));

        await _audit.WriteAsync(AuditActions.SessionRevoked, "user", id.ToString(), user.UserName, new { session = sessionId }, ct: ct);
        return NoContent();
    }

    /// <summary>Signs out all of the user's sessions.</summary>
    [HttpDelete("{id:int}/sessions")]
    public async Task<ActionResult<object>> RevokeAllSessions(int id, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        // When signing out your own sessions, the current one stays open
        var keep = id == User.GetPmUserId() ? User.GetPmSessionId() : null;
        var count = await _sessions.RevokeAllAsync(id, keep, ct);
        await _audit.WriteAsync(AuditActions.SessionsRevoked, "user", id.ToString(), user.UserName, new { count }, ct: ct);
        return new { revoked = count };
    }

    private UserDto Readable(UserDto dto) => dto with { Email = _emails.Unprotect(dto.Email) };

    private static IQueryable<UserDto> Project(IQueryable<PmUser> query)
    {
        var now = DateTime.UtcNow;
        return query.Select(u => new UserDto(
            u.Id,
            u.UserName,
            u.Email,
            u.IsActive,
            u.CreatedAt,
            u.UserRoles.Select(ur => new RoleSummaryDto(ur.Role.Id, ur.Role.Name)).ToList(),
            u.Lockout != null && u.Lockout.LockoutEnd > now ? u.Lockout.LockoutEnd : null));
    }
}
