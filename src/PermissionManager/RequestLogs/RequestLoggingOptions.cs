using Microsoft.EntityFrameworkCore;

namespace PermissionManager.RequestLogs;

/// <summary>
/// Request logging settings. Turned on with o.UseRequestLogging(log => { ... }).
/// </summary>
public class RequestLoggingOptions
{
    /// <summary>Is request logging on? Off by default; o.UseRequestLogging() turns it on.</summary>
    public bool Enabled { get; set; }

    /// <summary>Write to the database (the "Request logs" page of the admin UI reads it).</summary>
    public bool WriteToDatabase { get; set; } = true;

    /// <summary>Also write to ILogger (Elastic, Seq, files... via Serilog etc.). All fields come in the log scope.</summary>
    public bool WriteToLogger { get; set; }

    /// <summary>A different database for the logs. When empty, the PermissionManager database is used.</summary>
    public Action<DbContextOptionsBuilder>? ConfigureDbContext { get; set; }

    public bool CaptureHeaders { get; set; } = true;
    public bool CaptureRequestBody { get; set; } = true;
    public bool CaptureResponseBody { get; set; } = true;

    /// <summary>Maximum number of bytes kept from each body. The rest is cut.</summary>
    public int MaxBodyBytes { get; set; } = 32 * 1024;

    /// <summary>Requests starting with these paths aren't logged (case-insensitive).</summary>
    public List<string> ExcludePaths { get; set; } = new() { "/swagger", "/openapi", "/favicon.ico", "/health" };

    /// <summary>Field names whose values are replaced with "***" in bodies and query strings (case-insensitive).</summary>
    public List<string> MaskedFields { get; set; } = new()
    {
        "password", "currentPassword", "newPassword", "confirmPassword",
        "accessToken", "refreshToken", "token", "reset",
        "secret", "clientSecret", "apiKey", "cardNumber", "cvv"
    };

    /// <summary>Headers whose values are masked.</summary>
    public List<string> RedactedHeaders { get; set; } = new()
    {
        "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie", "X-Api-Key"
    };

    /// <summary>Entries older than this many days are deleted (at startup and once a day). 0 = never.</summary>
    public int RetentionDays { get; set; } = 30;

    /// <summary>Maximum entries waiting in memory; when full, new entries are dropped (the app doesn't slow down).</summary>
    public int QueueCapacity { get; set; } = 10_000;

    public int BatchSize { get; set; } = 200;

    /// <summary>How often entries are written in batches.</summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(1);

    internal List<Type> SinkTypes { get; } = new();

    /// <summary>Write to the database. With configure, the entries go to another database.</summary>
    public RequestLoggingOptions ToDatabase(Action<DbContextOptionsBuilder>? configure = null)
    {
        WriteToDatabase = true;
        ConfigureDbContext = configure;
        return this;
    }

    /// <summary>Write to ILogger (Elastic, Seq, files... via Serilog / NLog).</summary>
    public RequestLoggingOptions ToLogger()
    {
        WriteToLogger = true;
        return this;
    }

    /// <summary>Your own target (e.g. Elasticsearch). TSink implements IPmRequestLogSink; created as a singleton.</summary>
    public RequestLoggingOptions To<TSink>() where TSink : class, IPmRequestLogSink
    {
        SinkTypes.Add(typeof(TSink));
        return this;
    }

    public RequestLoggingOptions Exclude(params string[] pathPrefixes)
    {
        ExcludePaths.AddRange(pathPrefixes);
        return this;
    }

    public RequestLoggingOptions Mask(params string[] fieldNames)
    {
        MaskedFields.AddRange(fieldNames);
        return this;
    }
}
