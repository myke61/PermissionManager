using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Models;

namespace PermissionManager.Controllers;

/// <summary>Audit log: who did what, and when. SuperAdmin only.</summary>
[ApiController]
[Route("api/pm/audit")]
[SuperAdminOnly]
public sealed class PmAuditController : ControllerBase
{
    private readonly PermissionDbContext _db;

    public PmAuditController(PermissionDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Newest first, page by page (take defaults to 50, at most 200; skip = page × take).
    /// action: action filter; search: searches actor/target names. total: number of entries matching the filter.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<AuditPageDto>> GetAll(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        [FromQuery] string? action = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 200);
        skip = Math.Max(0, skip);

        var query = _db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(a => a.Action == action);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(a =>
                (a.ActorUserName != null && a.ActorUserName.Contains(term)) ||
                (a.TargetName != null && a.TargetName.Contains(term)));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.Timestamp)
            .ThenByDescending(a => a.Id)
            .Skip(skip)
            .Take(take)
            .Select(a => new AuditLogDto(a.Id, a.Timestamp, a.Action, a.ActorUserId, a.ActorUserName,
                a.TargetType, a.TargetId, a.TargetName, a.Details, a.IpAddress))
            .ToListAsync(ct);

        return new AuditPageDto(total, items);
    }
}
