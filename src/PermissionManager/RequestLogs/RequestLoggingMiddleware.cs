using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using PermissionManager.Authorization;
using PermissionManager.Options;

namespace PermissionManager.RequestLogs;

internal sealed class RequestLoggingStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<RequestLoggingMiddleware>();
        next(app);
    };
}

/// <summary>
/// Logs every request (method, path, status, duration, IP, user, headers, request and response body).
/// Runs at the very start of the pipeline; user and endpoint are read after the request completes.
/// </summary>
internal sealed class RequestLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly RequestLoggingOptions _settings;
    private readonly RequestLogQueue _queue;
    private readonly RequestLogMasking _masking;
    private readonly string[] _excluded;

    public RequestLoggingMiddleware(RequestDelegate next, PermissionManagerOptions options, RequestLogQueue queue)
    {
        _next = next;
        _settings = options.RequestLogging;
        _queue = queue;
        _masking = new RequestLogMasking(_settings);
        _excluded = _settings.ExcludePaths
            .Append(options.AdminUiPath)            // the admin UI HTML page
            .Append("/api/pm/request-logs")         // reading the logs must not create new entries
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.TrimEnd('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var path = request.PathBase.Add(request.Path).Value ?? "/";

        if (IsExcluded(path))
        {
            await _next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        var entry = new PmRequestLog
        {
            Timestamp = DateTime.UtcNow,
            Method = request.Method,
            Path = Truncate(path, 2048)!,
            QueryString = Truncate(_masking.MaskQuery(request.QueryString.Value), 2048),
            TraceId = Truncate(Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier, 128),
            IpAddress = Truncate(context.Connection.RemoteIpAddress?.ToString(), 64),
            UserAgent = Truncate(request.Headers.UserAgent.ToString(), 512),
            Referer = Truncate(request.Headers.Referer.ToString(), 1024),
            RequestContentType = Truncate(request.ContentType, 256),
            RequestSize = request.ContentLength
        };
        if (string.IsNullOrEmpty(entry.UserAgent)) entry.UserAgent = null;
        if (string.IsNullOrEmpty(entry.Referer)) entry.Referer = null;

        if (_settings.CaptureHeaders)
            entry.RequestHeaders = SerializeHeaders(request.Headers);

        if (_settings.CaptureRequestBody && IsText(request.ContentType) && request.ContentLength != 0)
            entry.RequestBody = await ReadRequestBodyAsync(request);

        Stream? originalBody = null;
        CaptureStream? capture = null;
        if (_settings.CaptureResponseBody)
        {
            originalBody = context.Response.Body;
            capture = new CaptureStream(originalBody, _settings.MaxBodyBytes);
            context.Response.Body = capture;
        }

        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            entry.Exception = Truncate(ex.ToString(), 8000);
            throw;
        }
        finally
        {
            if (capture is not null)
                context.Response.Body = originalBody!;

            entry.DurationMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            entry.StatusCode = entry.Exception is not null && !context.Response.HasStarted ? 500 : context.Response.StatusCode;
            entry.ResponseContentType = Truncate(context.Response.ContentType, 256);
            entry.ResponseSize = capture?.TotalBytes ?? context.Response.ContentLength;

            if (capture is not null && capture.TotalBytes > 0 && IsText(context.Response.ContentType))
            {
                var text = Encoding.UTF8.GetString(capture.Captured);
                entry.ResponseBody = _masking.MaskBody(text, context.Response.ContentType) + (capture.Truncated ? " …[truncated]" : "");
            }
            capture?.Dispose();

            entry.UserId = context.User.GetPmUserId();
            entry.UserName = Truncate(context.User.FindFirst(PmClaimTypes.UserName)?.Value, 256);

            var endpoint = context.GetEndpoint();
            var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();
            entry.Endpoint = Truncate(
                action is not null ? PermissionKey.From(action)
                : endpoint is not null ? PermissionDiscovery.MinimalKey(endpoint) ?? endpoint.DisplayName
                : null, 256);

            _queue.Enqueue(entry);
        }
    }

    private bool IsExcluded(string path)
    {
        foreach (var prefix in _excluded)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && (path.Length == prefix.Length || path[prefix.Length] == '/' || path[prefix.Length] == '.'))
                return true;
        }
        return false;
    }

    private async Task<string?> ReadRequestBodyAsync(HttpRequest request)
    {
        request.EnableBuffering();
        var limit = _settings.MaxBodyBytes;
        var buffer = new byte[limit + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await request.Body.ReadAsync(buffer.AsMemory(read, buffer.Length - read));
            if (n == 0) break;
            read += n;
        }
        request.Body.Position = 0;

        var truncated = read > limit;
        var text = Encoding.UTF8.GetString(buffer, 0, Math.Min(read, limit));
        return _masking.MaskBody(text, request.ContentType) + (truncated ? " …[truncated]" : "");
    }

    private string SerializeHeaders(IHeaderDictionary headers)
    {
        var dict = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
            dict[name] = _masking.MaskHeaderValue(name, value.ToString());
        return JsonSerializer.Serialize(dict);
    }

    private static bool IsText(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType)) return false;
        return contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("javascript", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("graphql", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}
