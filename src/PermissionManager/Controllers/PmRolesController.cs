using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Entities;
using PermissionManager.Models;
using PermissionManager.Options;
using PermissionManager.Services;

namespace PermissionManager.Controllers;

[ApiController]
[Route("api/pm/roles")]
[SuperAdminOnly]
public sealed class PmRolesController : ControllerBase
{
    private readonly PermissionDbContext _db;
    private readonly IPermissionService _permissions;
    private readonly PermissionManagerOptions _options;
    private readonly IPmAuditLog _audit;

    public PmRolesController(PermissionDbContext db, IPermissionService permissions, PermissionManagerOptions options, IPmAuditLog audit)
    {
        _audit = audit;
        _db = db;
        _permissions = permissions;
        _options = options;
    }

    [HttpGet]
    public async Task<ActionResult<List<RoleDto>>> GetAll(CancellationToken ct) =>
        await Project(_db.Roles.AsNoTracking().OrderBy(r => r.Name)).ToListAsync(ct);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<RoleDto>> GetById(int id, CancellationToken ct)
    {
        var role = await Project(_db.Roles.AsNoTracking().Where(r => r.Id == id)).FirstOrDefaultAsync(ct);
        if (role is null) return NotFound();
        return role;
    }

    [HttpPost]
    public async Task<ActionResult<RoleDto>> Create(CreateRoleRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
            return BadRequest(new ErrorResponse("Role name can't be empty.", Code: "role_name_required"));
        if (await _db.Roles.AnyAsync(r => r.Name == name, ct))
            return Conflict(new ErrorResponse($"The role '{name}' already exists.", Code: "role_name_taken"));

        var (permissions, missing) = await _db.ResolvePermissionsAsync(request.PermissionKeys, ct);
        if (missing.Count > 0)
            return BadRequest(new ErrorResponse("Permission(s) not found.", missing, "permissions_not_found"));

        var role = new PmRole { Name = name, Description = request.Description?.Trim() };
        foreach (var p in permissions)
            role.RolePermissions.Add(new PmRolePermission { PermissionId = p.Id });

        _db.Roles.Add(role);
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);

        var dto = await Project(_db.Roles.AsNoTracking().Where(r => r.Id == role.Id)).FirstAsync(ct);
        await _audit.WriteAsync(AuditActions.RoleCreated, "role", role.Id.ToString(), role.Name,
            new { description = role.Description, permissions = dto.Permissions }, ct: ct);
        return CreatedAtAction(nameof(GetById), new { id = role.Id }, dto);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UpdateRoleRequest request, CancellationToken ct)
    {
        var role = await _db.Roles.FindAsync(new object[] { id }, ct);
        if (role is null) return NotFound();

        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
            return BadRequest(new ErrorResponse("Role name can't be empty.", Code: "role_name_required"));
        if (IsSuperAdmin(role) && !string.Equals(name, role.Name, StringComparison.Ordinal))
            return BadRequest(new ErrorResponse("The SuperAdmin role can't be renamed.", Code: "superadmin_role_rename"));
        if (await _db.Roles.AnyAsync(r => r.Name == name && r.Id != id, ct))
            return Conflict(new ErrorResponse($"The role '{name}' already exists.", Code: "role_name_taken"));

        var changes = new Dictionary<string, object?>();
        if (!string.Equals(role.Name, name, StringComparison.Ordinal))
            changes["name"] = new { from = role.Name, to = name };
        var description = request.Description?.Trim();
        if (!string.Equals(role.Description ?? "", description ?? "", StringComparison.Ordinal))
            changes["description"] = new { from = role.Description, to = description };

        role.Name = name;
        role.Description = description;
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);

        if (changes.Count > 0)
            await _audit.WriteAsync(AuditActions.RoleUpdated, "role", id.ToString(), role.Name, changes, ct: ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var role = await _db.Roles.FindAsync(new object[] { id }, ct);
        if (role is null) return NotFound();
        if (IsSuperAdmin(role))
            return BadRequest(new ErrorResponse("The SuperAdmin role can't be deleted.", Code: "superadmin_role_delete"));

        _db.Roles.Remove(role);
        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);
        await _audit.WriteAsync(AuditActions.RoleDeleted, "role", id.ToString(), role.Name, ct: ct);
        return NoContent();
    }

    /// <summary>Replaces the role's permissions with the given list.</summary>
    [HttpPut("{id:int}/permissions")]
    public async Task<IActionResult> SetPermissions(int id, SetPermissionsRequest request, CancellationToken ct)
    {
        if (!await _db.Roles.AnyAsync(r => r.Id == id, ct)) return NotFound();

        var (permissions, missing) = await _db.ResolvePermissionsAsync(request.PermissionKeys, ct);
        if (missing.Count > 0)
            return BadRequest(new ErrorResponse("Permission(s) not found.", missing, "permissions_not_found"));

        var target = permissions.Select(p => p.Id).ToHashSet();
        var current = await _db.RolePermissions.Where(rp => rp.RoleId == id).ToListAsync(ct);
        var removedIds = current.Where(c => !target.Contains(c.PermissionId)).Select(c => c.PermissionId).ToList();
        var addedIds = target.Where(t => current.All(c => c.PermissionId != t)).ToList();

        _db.RolePermissions.RemoveRange(current.Where(c => !target.Contains(c.PermissionId)));
        foreach (var pid in addedIds)
            _db.RolePermissions.Add(new PmRolePermission { RoleId = id, PermissionId = pid });

        await _db.SaveChangesAsync(ct);
        await _permissions.InvalidateCacheAsync(ct);

        if (addedIds.Count > 0 || removedIds.Count > 0)
        {
            var changedIds = addedIds.Concat(removedIds).ToList();
            var keys = await _db.Permissions.Where(p => changedIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Key, ct);
            var roleName = await _db.Roles.Where(r => r.Id == id).Select(r => r.Name).FirstAsync(ct);
            await _audit.WriteAsync(AuditActions.RolePermissionsChanged, "role", id.ToString(), roleName, new
            {
                added = addedIds.Select(p => keys.GetValueOrDefault(p, p.ToString())).OrderBy(k => k).ToList(),
                removed = removedIds.Select(p => keys.GetValueOrDefault(p, p.ToString())).OrderBy(k => k).ToList()
            }, ct: ct);
        }

        return NoContent();
    }

    private bool IsSuperAdmin(PmRole role) =>
        string.Equals(role.Name, _options.SuperAdminRoleName, StringComparison.OrdinalIgnoreCase);

    private static IQueryable<RoleDto> Project(IQueryable<PmRole> query) =>
        query.Select(r => new RoleDto(
            r.Id,
            r.Name,
            r.Description,
            r.RolePermissions.Select(rp => rp.Permission.Key).ToList(),
            r.UserRoles.Count));
}
