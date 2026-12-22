using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using PermissionManager.Options;

namespace PermissionManager.Extensions;

/// <summary>
/// Serves the built-in admin UI (AdminUi/index.html) at AdminUiPath.
/// Added automatically through an IStartupFilter; nothing else is needed.
/// </summary>
internal sealed class AdminUiStartupFilter : IStartupFilter
{
    private readonly PermissionManagerOptions _options;

    public AdminUiStartupFilter(PermissionManagerOptions options)
    {
        _options = options;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        if (_options.EnableAdminUi && _options.EnableManagementApi)
            app.UseMiddleware<AdminUiMiddleware>();
        next(app);
    };
}

internal sealed class AdminUiMiddleware
{
    private const string ResourceName = "PermissionManager.AdminUi.index.html";
    private const string I18nPrefix = "PermissionManager.AdminUi.i18n.";

    /// <summary>
    /// Merges the AdminUi/i18n/*.json files into one object: { "en": {...}, "tr": {...} }.
    /// Embedded into the page; no extra request.
    /// </summary>
    private static readonly Lazy<string> Translations = new(() =>
    {
        var assembly = typeof(AdminUiMiddleware).Assembly;
        var languages = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(I18nPrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                using (JsonDocument.Parse(json)) { }   // fail clearly at startup if a file is broken
                var language = name[I18nPrefix.Length..^".json".Length];
                return JsonSerializer.Serialize(language) + ":" + json;
            })
            .ToList();

        if (languages.Count == 0)
            throw new InvalidOperationException("PermissionManager: no language file found under AdminUi/i18n.");

        // Escape "</" so it can't break out of <script> (still valid JSON).
        return ("{" + string.Join(",", languages) + "}").Replace("</", "<\\/");
    });

    private static readonly Lazy<string> Html = new(() =>
    {
        using var stream = typeof(AdminUiMiddleware).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"PermissionManager: embedded resource '{ResourceName}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    private readonly RequestDelegate _next;
    private readonly PathString _path;
    private readonly string _loginMode;
    private readonly PermissionManagerOptions _options;

    public AdminUiMiddleware(RequestDelegate next, PermissionManagerOptions options)
    {
        _next = next;
        _path = new PathString(options.AdminUiPath.TrimEnd('/'));
        _loginMode = options.LoginWith.ToString();
        _options = options;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var isGet = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);
        var matches = request.Path.Equals(_path, StringComparison.OrdinalIgnoreCase)
                      || request.Path.Equals(_path.Add("/"), StringComparison.OrdinalIgnoreCase);

        if (!isGet || !matches)
        {
            await _next(context);
            return;
        }

        var apiBase = request.PathBase.Add("/api/pm").Value ?? "/api/pm";
        var html = Html.Value
            .Replace("__PM_API_BASE__", apiBase)
            .Replace("__PM_LOGIN_MODE__", _loginMode)
            .Replace("__PM_I18N__", Translations.Value)
            .Replace("__PM_FEATURES__", JsonSerializer.Serialize(new
            {
                passwordReset = _options.PasswordReset.Enabled
                    && context.RequestServices.GetService(typeof(PermissionManager.Services.IPmEmailSender)) is not null,
                auditLog = _options.AuditLog.Enabled,
                requestLogs = _options.RequestLogging.Enabled && _options.RequestLogging.WriteToDatabase
            }));

        var headers = context.Response.Headers;
        headers.ContentType = "text/html; charset=utf-8";
        headers.CacheControl = "no-store";
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Content-Security-Policy"] =
            "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; img-src 'self' data:; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";

        if (HttpMethods.IsHead(request.Method))
            return;

        await context.Response.WriteAsync(html);
    }
}
