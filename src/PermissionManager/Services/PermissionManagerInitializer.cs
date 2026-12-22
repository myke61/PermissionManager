using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Entities;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.Options;
using PermissionManager.RequestLogs;

namespace PermissionManager.Services;

/// <summary>
/// At startup: creates the tables, discovers controller actions and writes them to the permission table,
/// creates the SuperAdmin role and the first admin user.
/// </summary>
internal sealed class PermissionManagerInitializer
{
    private readonly PermissionDbContext _db;
    private readonly IActionDescriptorCollectionProvider _actions;
    private readonly PermissionManagerOptions _options;
    private readonly IPasswordHasher<PmUser> _hasher;
    private readonly IPermissionService _permissions;
    private readonly ILogger<PermissionManagerInitializer> _logger;
    private readonly IServiceProvider _services;

    public PermissionManagerInitializer(
        IServiceProvider services,
        PermissionDbContext db,
        IActionDescriptorCollectionProvider actions,
        PermissionManagerOptions options,
        IPasswordHasher<PmUser> hasher,
        IPermissionService permissions,
        ILogger<PermissionManagerInitializer> logger)
    {
        _db = db;
        _actions = actions;
        _options = options;
        _hasher = hasher;
        _permissions = permissions;
        _logger = logger;
        _services = services;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_options.CreateTablesIfMissing)
        {
            await SchemaHelper.EnsureTablesAsync(_db, _logger, ct);

            // Request logs live in a separate DbContext (same or another database)
            if (_services.GetService<RequestLogDbContext>() is { } logDb)
                await SchemaHelper.EnsureTablesAsync(logDb, _logger, ct);
        }

        await PermissionManager.Security.EmailEncryptionMigrator.RunAsync(
            _db, _services.GetRequiredService<PermissionManager.Security.PmEmailProtector>(), _options.EmailEncryption, _logger, ct);
        await RetryOnConflictAsync(() => SyncPermissionsAsync(full: false, ct), ct);
        await RetryOnConflictAsync(() => SeedAsync(ct), ct);
        await CleanupAuditLogAsync(ct);
        await RequestLogRetention.CleanupAsync(_services, _options, _logger, ct);
        await _permissions.InvalidateCacheAsync(ct);
    }

    /// <summary>
    /// When several instances start at the same time they can insert the same permission or seed the same admin;
    /// the unique index rejects the second one. Re-read the database and try again: the work is idempotent.
    /// </summary>
    internal async Task RetryOnConflictAsync(Func<Task> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await work();
                return;
            }
            catch (DbUpdateException ex) when (attempt < 3)
            {
                _logger.LogWarning(ex, "PermissionManager: concurrent startup detected (attempt {Attempt}), retrying.", attempt);
                _db.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(300 * attempt), ct);
            }
        }
    }

    private async Task CleanupAuditLogAsync(CancellationToken ct)
    {
        var settings = _options.AuditLog;
        if (!settings.Enabled || settings.RetentionDays <= 0 || !_db.Database.IsRelational())
            return;

        var cutoff = DateTime.UtcNow.AddDays(-settings.RetentionDays);
        var deleted = await _db.AuditLogs.Where(a => a.Timestamp < cutoff).ExecuteDeleteAsync(ct);
        if (deleted > 0)
            _logger.LogInformation("PermissionManager: deleted {Count} old audit log entries (older than {Days} days).", deleted, settings.RetentionDays);
    }

    /// <summary>
    /// Writes controller actions and (when full) minimal API endpoints protected with RequirePermission to the
    /// permission table. When full = false (at startup, minimal APIs may not be mapped yet) permissions that
    /// disappeared from code are left alone; the full sync runs after the application has started.
    /// </summary>
    public async Task SyncPermissionsAsync(bool full, CancellationToken ct = default)
    {
        var endpoints = full ? _services.GetService<EndpointDataSource>() : null;
        var discovered = PermissionDiscovery.Discover(_actions, endpoints)
            .Select(d => new PmPermission
            {
                Key = d.Key,
                Area = d.Area,
                Controller = d.Controller,
                Action = d.Action,
                HttpMethods = Truncate(d.HttpMethods ?? string.Empty, 64),
                Route = Truncate(d.Route ?? string.Empty, 512)
            })
            .ToList();

        var existing = await _db.Permissions.ToListAsync(ct);
        var existingByKey = existing.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);
        var discoveredKeys = new HashSet<string>(discovered.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);

        int added = 0, removed = 0;
        foreach (var d in discovered)
        {
            if (existingByKey.TryGetValue(d.Key, out var e))
            {
                e.Area = d.Area;
                e.Controller = d.Controller;
                e.Action = d.Action;
                e.HttpMethods = d.HttpMethods;
                e.Route = d.Route;
            }
            else
            {
                _db.Permissions.Add(d);
                added++;
            }
        }

        // SuperAdmin-only actions can't be permissions; delete leftovers from older versions (and their assignments).
        var superAdminOnly = PermissionDiscovery.SuperAdminOnlyKeys(_actions, endpoints);
        var adminOnlyLeftovers = existing.Where(e => superAdminOnly.Contains(e.Key)).ToList();
        if (adminOnlyLeftovers.Count > 0)
        {
            _db.Permissions.RemoveRange(adminOnlyLeftovers);
            removed += adminOnlyLeftovers.Count;
        }

        if (full)
        {
            var stale = existing.Where(e => !discoveredKeys.Contains(e.Key) && !superAdminOnly.Contains(e.Key)).ToList();
            if (_options.RemoveStalePermissions)
            {
                _db.Permissions.RemoveRange(stale);
                removed += stale.Count;
            }
            else if (stale.Count > 0)
            {
                _logger.LogWarning(
                    "PermissionManager: keeping {Count} permission(s) that are no longer in code: {Keys}",
                    stale.Count, string.Join(", ", stale.Select(s => s.Key)));
            }
        }

        await _db.SaveChangesAsync(ct);
        if (full)
            _logger.LogInformation(
                "PermissionManager: discovered {Total} permissions ({Added} new, {Removed} deleted).",
                discovered.Count, added, removed);
    }

    private async Task SeedAsync(CancellationToken ct)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Name == _options.SuperAdminRoleName, ct);
        if (role is null)
        {
            role = new PmRole { Name = _options.SuperAdminRoleName, Description = "Role with every permission" };
            _db.Roles.Add(role);
            await _db.SaveChangesAsync(ct);
        }

        if (!_options.SeedAdmin.Enabled || await _db.Users.AnyAsync(ct))
            return;

        var seed = _options.SeedAdmin;
        var userName = seed.UserName?.Trim() ?? string.Empty;
        var email = EmailHelper.Normalize(seed.Email);

        // Email login: if UseAdmin("admin@company.com", "password") was used, use it as the email too.
        if (_options.LoginWith != LoginIdentifier.UserName)
        {
            if (email is null && userName.Contains('@'))
                email = EmailHelper.Normalize(userName);
            if (userName.Length == 0 && email is not null)
                userName = email;
        }

        if (userName.Length == 0 || string.IsNullOrEmpty(seed.Password))
            throw new InvalidOperationException(
                "PermissionManager: the database has no users and no first admin was given. " +
                "Define one in Program.cs with AddPermissionManager(o => o.UseAdmin(\"userName\", \"password\")).");

        if (_options.LoginWith == LoginIdentifier.Email && email is null)
            throw new InvalidOperationException(
                "PermissionManager: email login is selected but no email was given for the admin. " +
                "E.g. o.UseAdmin(\"admin@company.com\", \"password\");");

        if (email is not null && !EmailHelper.IsValid(email))
            throw new InvalidOperationException($"PermissionManager: invalid admin email: '{email}'.");

        if (PasswordPolicy.Validate(seed.Password, _options.Password) is { } passwordError)
            throw new InvalidOperationException(
                $"PermissionManager: the admin password given with UseAdmin doesn't meet the password rules: {passwordError.Error}");

        var admin = new PmUser
        {
            UserName = userName,
            Email = _services.GetRequiredService<PermissionManager.Security.IPmEmailProtector>().Protect(email),
            IsActive = true
        };
        admin.PasswordHash = _hasher.HashPassword(admin, seed.Password);
        admin.UserRoles.Add(new PmUserRole { RoleId = role.Id });

        _db.Users.Add(admin);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "PermissionManager: created the first admin user '{UserName}'.", admin.UserName);
    }

    private static string? Truncate(string value, int max) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= max ? value : value[..max];
}
