using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PermissionManager.Data;

namespace PermissionManager.RequestLogs;

/// <summary>Writes entries to the database (Pm_RequestLogs).</summary>
internal sealed class DatabaseRequestLogSink : IPmRequestLogSink
{
    private readonly IServiceScopeFactory _scopes;

    public DatabaseRequestLogSink(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
    }

    public async Task WriteAsync(IReadOnlyList<PmRequestLog> batch, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RequestLogDbContext>();
        db.RequestLogs.AddRange(batch);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Writes entries to ILogger. With Serilog etc. they can go to Elasticsearch, Seq or files.
/// All fields come as structured properties in the log scope.
/// </summary>
internal sealed class LoggerRequestLogSink : IPmRequestLogSink
{
    private readonly ILogger _logger;

    public LoggerRequestLogSink(ILoggerFactory factory)
    {
        _logger = factory.CreateLogger("PermissionManager.RequestLog");
    }

    public Task WriteAsync(IReadOnlyList<PmRequestLog> batch, CancellationToken ct)
    {
        foreach (var e in batch)
        {
            var level = e.StatusCode >= 500 || e.Exception is not null ? LogLevel.Error
                : e.StatusCode >= 400 ? LogLevel.Warning
                : LogLevel.Information;

            using (_logger.BeginScope(new Dictionary<string, object?>
            {
                ["RequestTimestamp"] = e.Timestamp,
                ["RequestMethod"] = e.Method,
                ["RequestPath"] = e.Path,
                ["RequestQuery"] = e.QueryString,
                ["StatusCode"] = e.StatusCode,
                ["DurationMs"] = e.DurationMs,
                ["Endpoint"] = e.Endpoint,
                ["TraceId"] = e.TraceId,
                ["ClientIp"] = e.IpAddress,
                ["UserAgent"] = e.UserAgent,
                ["Referer"] = e.Referer,
                ["UserId"] = e.UserId,
                ["UserName"] = e.UserName,
                ["RequestHeaders"] = e.RequestHeaders,
                ["RequestContentType"] = e.RequestContentType,
                ["RequestBody"] = e.RequestBody,
                ["ResponseContentType"] = e.ResponseContentType,
                ["ResponseBody"] = e.ResponseBody
            }))
            {
                _logger.Log(level,
                    "HTTP {RequestMethod} {RequestPath} → {StatusCode} ({DurationMs} ms) user={UserName} ip={ClientIp}{Error}",
                    e.Method, e.Path, e.StatusCode, e.DurationMs, e.UserName ?? "-", e.IpAddress ?? "-",
                    e.Exception is null ? "" : " error=" + e.Exception.Split('\n')[0]);
            }
        }
        return Task.CompletedTask;
    }
}
