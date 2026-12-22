using Microsoft.EntityFrameworkCore;
using PermissionManager.Entities;
using PermissionManager.Options;

namespace PermissionManager.Data;

public class PermissionDbContext : DbContext
{
    private readonly PermissionManagerOptions _pm;

    public PermissionDbContext(DbContextOptions<PermissionDbContext> options, PermissionManagerOptions pm)
        : base(options)
    {
        _pm = pm;
    }

    public DbSet<PmUser> Users => Set<PmUser>();
    public DbSet<PmRole> Roles => Set<PmRole>();
    public DbSet<PmPermission> Permissions => Set<PmPermission>();
    public DbSet<PmUserRole> UserRoles => Set<PmUserRole>();
    public DbSet<PmRolePermission> RolePermissions => Set<PmRolePermission>();
    public DbSet<PmRefreshToken> RefreshTokens => Set<PmRefreshToken>();
    public DbSet<PmUserLockout> UserLockouts => Set<PmUserLockout>();
    public DbSet<PmPasswordResetToken> PasswordResetTokens => Set<PmPasswordResetToken>();
    public DbSet<PmAuditLog> AuditLogs => Set<PmAuditLog>();
    public DbSet<PmSession> Sessions => Set<PmSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        if (!string.IsNullOrWhiteSpace(_pm.Schema))
            modelBuilder.HasDefaultSchema(_pm.Schema);

        var p = _pm.TablePrefix ?? string.Empty;

        modelBuilder.Entity<PmUser>(e =>
        {
            e.ToTable(p + "Users");
            e.HasKey(x => x.Id);
            e.Property(x => x.UserName).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.UserName).IsUnique();
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.PasswordHash).IsRequired();
        });

        modelBuilder.Entity<PmRole>(e =>
        {
            e.ToTable(p + "Roles");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Description).HasMaxLength(512);
        });

        modelBuilder.Entity<PmPermission>(e =>
        {
            e.ToTable(p + "Permissions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Key).HasMaxLength(256).IsRequired();
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Area).HasMaxLength(128);
            e.Property(x => x.Controller).HasMaxLength(128).IsRequired();
            e.Property(x => x.Action).HasMaxLength(128).IsRequired();
            e.Property(x => x.HttpMethods).HasMaxLength(64);
            e.Property(x => x.Route).HasMaxLength(512);
        });

        modelBuilder.Entity<PmUserRole>(e =>
        {
            e.ToTable(p + "UserRoles");
            e.HasKey(x => new { x.UserId, x.RoleId });
            e.HasOne(x => x.User).WithMany(x => x.UserRoles).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany(x => x.UserRoles).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PmRolePermission>(e =>
        {
            e.ToTable(p + "RolePermissions");
            e.HasKey(x => new { x.RoleId, x.PermissionId });
            e.HasOne(x => x.Role).WithMany(x => x.RolePermissions).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Permission).WithMany().HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PmRefreshToken>(e =>
        {
            e.ToTable(p + "RefreshTokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.ReplacedByTokenHash).HasMaxLength(64);
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany(x => x.RefreshTokens).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PmPasswordResetToken>(e =>
        {
            e.ToTable(p + "PasswordResetTokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PmAuditLog>(e =>
        {
            e.ToTable(p + "AuditLogs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.ActorUserName).HasMaxLength(256);
            e.Property(x => x.TargetType).HasMaxLength(32);
            e.Property(x => x.TargetId).HasMaxLength(64);
            e.Property(x => x.TargetName).HasMaxLength(256);
            e.Property(x => x.Details).HasMaxLength(4000);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => x.Action);
        });

        modelBuilder.Entity<PmUserLockout>(e =>
        {
            e.ToTable(p + "UserLockouts");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne(x => x.User).WithOne(x => x.Lockout).HasForeignKey<PmUserLockout>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PmSession>(e =>
        {
            e.ToTable(p + "Sessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(32).ValueGeneratedNever();
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(512);
            e.Property(x => x.DeviceName).HasMaxLength(128);
            e.Property(x => x.CurrentTokenHash).HasMaxLength(64);
            e.HasIndex(x => x.CurrentTokenHash);
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany(x => x.Sessions).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
