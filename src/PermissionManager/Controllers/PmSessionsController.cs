using Microsoft.AspNetCore.Mvc;
using PermissionManager.Authorization;
using PermissionManager.Models;
using PermissionManager.Services;

namespace PermissionManager.Controllers;

/// <summary>The signed-in user's own active sessions (devices).</summary>
[ApiController]
[Route("api/pm/auth/sessions")]
[SkipPermissionCheck]
public sealed class PmSessionsController : ControllerBase
{
    private readonly IPmSessionService _sessions;
    private readonly IPmAuditLog _audit;

    public PmSessionsController(IPmSessionService sessions, IPmAuditLog audit)
    {
        _sessions = sessions;
        _audit = audit;
    }

    /// <summary>Open sessions; this device has isCurrent = true.</summary>
    [HttpGet]
    public async Task<ActionResult<List<SessionDto>>> List(CancellationToken ct)
    {
        var userId = User.GetPmUserId();
        if (userId is null) return Unauthorized();
        return await _sessions.ListAsync(userId.Value, User.GetPmSessionId(), ct);
    }

    /// <summary>Signs out one session: that device is signed out right away.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Revoke(string id, CancellationToken ct)
    {
        var userId = User.GetPmUserId();
        if (userId is null) return Unauthorized();

        if (!await _sessions.RevokeAsync(userId.Value, id, ct))
            return NotFound(new ErrorResponse("Session not found.", Code: "session_not_found"));

        await _audit.WriteAsync(AuditActions.SessionRevoked, "user", userId.Value.ToString(), User.Identity?.Name,
            new { session = id }, ct: ct);
        return NoContent();
    }

    /// <summary>Signs out every session except this device.</summary>
    [HttpPost("revoke-others")]
    public async Task<ActionResult<object>> RevokeOthers(CancellationToken ct)
    {
        var userId = User.GetPmUserId();
        if (userId is null) return Unauthorized();

        var count = await _sessions.RevokeAllAsync(userId.Value, User.GetPmSessionId(), ct);
        await _audit.WriteAsync(AuditActions.SessionsRevoked, "user", userId.Value.ToString(), User.Identity?.Name,
            new { count, keptCurrent = true }, ct: ct);
        return new { revoked = count };
    }
}
