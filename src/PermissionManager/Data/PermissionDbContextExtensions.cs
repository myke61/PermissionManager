using Microsoft.EntityFrameworkCore;
using PermissionManager.Entities;

namespace PermissionManager.Data;

internal static class PermissionDbContextExtensions
{
    /// <summary>Matches the given permission keys with the database records and returns the ones not found.</summary>
    public static async Task<(List<PmPermission> Found, List<string> Missing)> ResolvePermissionsAsync(
        this PermissionDbContext db, IEnumerable<string>? keys, CancellationToken ct)
    {
        var list = (keys ?? Enumerable.Empty<string>())
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (list.Count == 0)
            return (new List<PmPermission>(), new List<string>());

        var found = await db.Permissions.Where(p => list.Contains(p.Key)).ToListAsync(ct);
        var missing = list
            .Where(k => !found.Any(f => string.Equals(f.Key, k, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        return (found, missing);
    }

    public static async Task<List<int>> FindMissingRoleIdsAsync(
        this PermissionDbContext db, IReadOnlyCollection<int> roleIds, CancellationToken ct)
    {
        if (roleIds.Count == 0) return new List<int>();
        var existing = await db.Roles.Where(r => roleIds.Contains(r.Id)).Select(r => r.Id).ToListAsync(ct);
        return roleIds.Except(existing).ToList();
    }
}
