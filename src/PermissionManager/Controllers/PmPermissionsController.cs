using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Models;

namespace PermissionManager.Controllers;

[ApiController]
[Route("api/pm/permissions")]
[SuperAdminOnly]
public sealed class PmPermissionsController : ControllerBase
{
    private readonly PermissionDbContext _db;
    private readonly IActionDescriptorCollectionProvider _actions;
    private readonly EndpointDataSource? _endpoints;

    public PmPermissionsController(PermissionDbContext db, IActionDescriptorCollectionProvider actions, IServiceProvider services)
    {
        _db = db;
        _actions = actions;
        _endpoints = services.GetService<EndpointDataSource>();
    }

    /// <summary>
    /// All permissions of the application as a controller → method tree, with human-readable names ([PermissionDisplay] /
    /// [PermissionGroup]), how many roles use them (0 = "New") and whether they were removed from code.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<List<PermissionControllerGroupDto>>> GetAll(CancellationToken ct)
    {
        var permissions = await _db.Permissions.AsNoTracking().ToListAsync(ct);
        var roleCounts = await _db.RolePermissions
            .GroupBy(rp => rp.PermissionId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var discovered = PermissionDiscovery.Discover(_actions, _endpoints)
            .ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);

        return permissions
            .GroupBy(p => new { p.Area, p.Controller })
            .OrderBy(g => g.Key.Area).ThenBy(g => g.Key.Controller)
            .Select(g => new PermissionControllerGroupDto(
                g.Key.Area,
                g.Key.Controller,
                g.OrderBy(p => p.Action)
                 .Select(p =>
                 {
                     discovered.TryGetValue(p.Key, out var d);
                     return new PermissionActionDto(p.Id, p.Key, p.Action, p.HttpMethods, p.Route,
                         IsStale: d is null,
                         DisplayName: d?.DisplayName,
                         Description: d?.Description,
                         RoleCount: roleCounts.GetValueOrDefault(p.Id));
                 })
                 .ToList(),
                g.Select(p => discovered.GetValueOrDefault(p.Key)?.GroupDisplayName).FirstOrDefault(n => n is not null)))
            .ToList();
    }
}
