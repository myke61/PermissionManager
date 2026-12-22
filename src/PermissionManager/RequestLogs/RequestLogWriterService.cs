using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PermissionManager.Options;

namespace PermissionManager.RequestLogs;

/// <summary>Writes queued entries to the sinks in batches in the background; deletes old entries once a day.</summary>
internal sealed class RequestLogWriterService : BackgroundService
{
    private readonly RequestLogQueue _queue;
    private readonly IReadOnlyList<IPmRequestLogSink> _sinks;
    private readonly PermissionManagerOptions _options;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<RequestLogWriterService> _logger;
    private long _reportedDrops;

    public RequestLogWriterService(
        RequestLogQueue queue,
        IEnumerable<IPmRequestLogSink> sinks,
        PermissionManagerOptions options,
        IServiceScopeFactory scopes,
        ILogger<RequestLogWriterService> logger)
    {
        _queue = queue;
        _sinks = sinks.ToList();
        _options = options;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = _options.RequestLogging;
        var nextCleanup = DateTime.UtcNow.AddDays(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await _queue.Reader.WaitToReadAsync(stoppingToken))
                    break;
                await Task.Delay(settings.FlushInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            await FlushAsync(CancellationToken.None);

            if (DateTime.UtcNow >= nextCleanup)
            {
                nextCleanup = DateTime.UtcNow.AddDays(1);
                using var scope = _scopes.CreateScope();
                await RequestLogRetention.CleanupAsync(scope.ServiceProvider, _options, _logger, CancellationToken.None);
            }
        }

        // On shutdown, write whatever is left in the queue
        await FlushAsync(CancellationToken.None);
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        var batchSize = Math.Max(1, _options.RequestLogging.BatchSize);
        while (true)
        {
            var batch = new List<PmRequestLog>(batchSize);
            while (batch.Count < batchSize && _queue.Reader.TryRead(out var entry))
                batch.Add(entry);
            if (batch.Count == 0)
                break;

            foreach (var sink in _sinks)
            {
                try
                {
                    await sink.WriteAsync(batch, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "PermissionManager: couldn't write {Count} request log entries to {Sink}.", batch.Count, sink.GetType().Name);
                }
            }
        }

        var dropped = _queue.Dropped;
        if (dropped > _reportedDrops)
        {
            _logger.LogWarning("PermissionManager: the request log queue is full; {Count} entries dropped so far.", dropped);
            _reportedDrops = dropped;
        }
    }
}

internal static class RequestLogRetention
{
    public static async Task CleanupAsync(IServiceProvider services, PermissionManagerOptions options, ILogger logger, CancellationToken ct)
    {
        var settings = options.RequestLogging;
        if (!settings.Enabled || settings.RetentionDays <= 0)
            return;

        var db = services.GetService<PermissionManager.Data.RequestLogDbContext>();
        if (db is null || !db.Database.IsRelational())
            return;

        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-settings.RetentionDays);
            var deleted = await db.RequestLogs.Where(r => r.Timestamp < cutoff).ExecuteDeleteAsync(ct);
            if (deleted > 0)
                logger.LogInformation("PermissionManager: deleted {Count} old request log entries (older than {Days} days).", deleted, settings.RetentionDays);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "PermissionManager: couldn't delete old request log entries.");
        }
    }
}
