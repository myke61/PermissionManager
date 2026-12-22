namespace PermissionManager.RequestLogs;

/// <summary>
/// Target that request logs are written to. Entries arrive in batches in the background.
/// Implement it for Elasticsearch, another database, a queue etc. and add it with log.To&lt;MySink&gt;().
/// Created as a singleton.
/// </summary>
public interface IPmRequestLogSink
{
    Task WriteAsync(IReadOnlyList<PmRequestLog> batch, CancellationToken ct);
}
