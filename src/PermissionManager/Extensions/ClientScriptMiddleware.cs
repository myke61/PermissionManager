using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using PermissionManager.Options;

namespace PermissionManager.Extensions;

/// <summary>Serves the frontend helper (pm-client.js and pm-client.d.ts). Added automatically through an IStartupFilter.</summary>
internal sealed class ClientScriptStartupFilter : IStartupFilter
{
    private readonly PermissionManagerOptions _options;

    public ClientScriptStartupFilter(PermissionManagerOptions options) => _options = options;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        if (_options.EnableClientScript)
            app.UseMiddleware<ClientScriptMiddleware>();
        next(app);
    };
}

internal sealed class ClientScriptMiddleware
{
    private sealed record Asset(byte[] Content, string ContentType, string ETag);

    private static readonly Lazy<Asset> Script = new(() => Load("PermissionManager.Client.pm-client.js", "text/javascript; charset=utf-8"));
    private static readonly Lazy<Asset> Types = new(() => Load("PermissionManager.Client.pm-client.d.ts", "text/plain; charset=utf-8"));

    private readonly RequestDelegate _next;
    private readonly PathString _scriptPath;
    private readonly PathString _typesPath;

    public ClientScriptMiddleware(RequestDelegate next, PermissionManagerOptions options)
    {
        _next = next;
        _scriptPath = new PathString(options.ClientScriptPath);
        _typesPath = new PathString(options.ClientScriptPath[..^".js".Length] + ".d.ts");
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        Lazy<Asset>? asset = null;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
        {
            if (request.Path.Equals(_scriptPath, StringComparison.OrdinalIgnoreCase)) asset = Script;
            else if (request.Path.Equals(_typesPath, StringComparison.OrdinalIgnoreCase)) asset = Types;
        }

        if (asset is null)
        {
            await _next(context);
            return;
        }

        var file = asset.Value;
        var headers = context.Response.Headers;
        headers.ContentType = file.ContentType;
        headers.CacheControl = "public, max-age=3600";
        headers.ETag = file.ETag;
        headers["X-Content-Type-Options"] = "nosniff";
        headers.AccessControlAllowOrigin = "*";   // so a frontend on another origin can load it with <script type="module"> too

        if (request.Headers.IfNoneMatch == file.ETag)
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        headers.ContentLength = file.Content.Length;
        if (HttpMethods.IsHead(request.Method))
            return;
        await context.Response.Body.WriteAsync(file.Content, context.RequestAborted);
    }

    private static Asset Load(string name, string contentType)
    {
        using var stream = typeof(ClientScriptMiddleware).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"PermissionManager: embedded resource '{name}' not found.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(bytes), 0, 8).ToLowerInvariant() + "\"";
        return new Asset(bytes, contentType, etag);
    }
}
