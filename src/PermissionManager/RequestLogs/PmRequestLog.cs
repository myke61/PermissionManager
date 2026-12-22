namespace PermissionManager.RequestLogs;

/// <summary>Log of one HTTP request. The database row and the entry sent to sinks are the same object.</summary>
public class PmRequestLog
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; }

    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string? QueryString { get; set; }
    public int StatusCode { get; set; }
    public int DurationMs { get; set; }

    /// <summary>Controller/action that handled the request (e.g. "Products.GetAll").</summary>
    public string? Endpoint { get; set; }
    public string? TraceId { get; set; }

    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? Referer { get; set; }
    public int? UserId { get; set; }
    public string? UserName { get; set; }

    /// <summary>JSON: { "Header-Name": "value" }. Headers such as Authorization and Cookie are masked.</summary>
    public string? RequestHeaders { get; set; }
    public string? RequestContentType { get; set; }
    public long? RequestSize { get; set; }
    public string? RequestBody { get; set; }

    public string? ResponseContentType { get; set; }
    public long? ResponseSize { get; set; }
    public string? ResponseBody { get; set; }

    public string? Exception { get; set; }
}
