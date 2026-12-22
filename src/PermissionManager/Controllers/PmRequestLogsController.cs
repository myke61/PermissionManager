using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Models;
using PermissionManager.RequestLogs;

namespace PermissionManager.Controllers;

/// <summary>Request logs (SuperAdmin only). Works when request logging writes to the database.</summary>
[ApiController]
[Route("api/pm/request-logs")]
[SuperAdminOnly]
public sealed class PmRequestLogsController : ControllerBase
{
    private readonly RequestLogDbContext? _db;

    public PmRequestLogsController(IServiceProvider services)
    {
        _db = services.GetService<RequestLogDbContext>();
    }

    /// <summary>
    /// Newest first, page by page (take defaults to 50, at most 200; skip = page × take), without bodies. status: "2xx" / "4xx" / "5xx" or an exact code (e.g. "404").
    /// path / user / ip: contains search.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<RequestLogPageDto>> GetAll(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        [FromQuery] string? method = null,
        [FromQuery] string? status = null,
        [FromQuery] string? path = null,
        [FromQuery] string? user = null,
        [FromQuery] string? ip = null,
        CancellationToken ct = default)
    {
        if (_db is null) return Disabled();

        take = Math.Clamp(take, 1, 200);
        skip = Math.Max(0, skip);
        var query = _db.RequestLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(method))
            query = query.Where(r => r.Method == method.ToUpperInvariant());

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim().ToLowerInvariant();
            if (s.Length == 3 && s.EndsWith("xx") && char.IsDigit(s[0]))
            {
                var from = (s[0] - '0') * 100;
                query = query.Where(r => r.StatusCode >= from && r.StatusCode < from + 100);
            }
            else if (int.TryParse(s, out var code))
            {
                query = query.Where(r => r.StatusCode == code);
            }
        }

        if (!string.IsNullOrWhiteSpace(path))
            query = query.Where(r => r.Path.Contains(path.Trim()));
        if (!string.IsNullOrWhiteSpace(user))
            query = query.Where(r => r.UserName != null && r.UserName.Contains(user.Trim()));
        if (!string.IsNullOrWhiteSpace(ip))
            query = query.Where(r => r.IpAddress != null && r.IpAddress.Contains(ip.Trim()));

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(r => r.Timestamp)
            .ThenByDescending(r => r.Id)
            .Skip(skip)
            .Take(take)
            .Select(r => new RequestLogSummaryDto(r.Id, r.Timestamp, r.Method, r.Path, r.QueryString, r.StatusCode,
                r.DurationMs, r.Endpoint, r.IpAddress, r.UserId, r.UserName, r.Exception != null))
            .ToListAsync(ct);

        return new RequestLogPageDto(total, items);
    }

    /// <summary>All details of one entry (headers and bodies included).</summary>
    [HttpGet("{id:long}")]
    public async Task<ActionResult<PmRequestLog>> GetById(long id, CancellationToken ct)
    {
        if (_db is null) return Disabled();
        var entry = await _db.RequestLogs.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (entry is null) return NotFound();
        return entry;
    }

    private ObjectResult Disabled() =>
        NotFound(new ErrorResponse("Request logging is off or doesn't write to the database.", Code: "request_logs_disabled"));
}
