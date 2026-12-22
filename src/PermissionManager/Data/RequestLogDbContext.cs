using Microsoft.EntityFrameworkCore;
using PermissionManager.Options;
using PermissionManager.RequestLogs;

namespace PermissionManager.Data;

/// <summary>
/// Separate DbContext for request logs. Uses the PermissionManager database by default;
/// log.ToDatabase(db => ...) sends them to another database.
/// </summary>
public class RequestLogDbContext : DbContext
{
    private readonly PermissionManagerOptions _pm;

    public RequestLogDbContext(DbContextOptions<RequestLogDbContext> options, PermissionManagerOptions pm)
        : base(options)
    {
        _pm = pm;
    }

    public DbSet<PmRequestLog> RequestLogs => Set<PmRequestLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        if (!string.IsNullOrWhiteSpace(_pm.Schema))
            modelBuilder.HasDefaultSchema(_pm.Schema);

        modelBuilder.Entity<PmRequestLog>(e =>
        {
            e.ToTable((_pm.TablePrefix ?? string.Empty) + "RequestLogs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Method).HasMaxLength(16).IsRequired();
            e.Property(x => x.Path).HasMaxLength(2048).IsRequired();
            e.Property(x => x.QueryString).HasMaxLength(2048);
            e.Property(x => x.Endpoint).HasMaxLength(256);
            e.Property(x => x.TraceId).HasMaxLength(128);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(512);
            e.Property(x => x.Referer).HasMaxLength(1024);
            e.Property(x => x.UserName).HasMaxLength(256);
            e.Property(x => x.RequestContentType).HasMaxLength(256);
            e.Property(x => x.ResponseContentType).HasMaxLength(256);
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => x.StatusCode);
            e.HasIndex(x => x.UserId);
        });
    }
}
