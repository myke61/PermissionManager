using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PermissionManager.RequestLogs;

/// <summary>Replaces secret values in bodies, query strings and headers with "***".</summary>
internal sealed class RequestLogMasking
{
    public const string Mask = "***";

    private static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly HashSet<string> _fields;
    private readonly HashSet<string> _headers;
    private readonly Regex? _jsonFallback;

    public RequestLogMasking(RequestLoggingOptions options)
    {
        _fields = new HashSet<string>(options.MaskedFields.Where(f => !string.IsNullOrWhiteSpace(f)), StringComparer.OrdinalIgnoreCase);
        _headers = new HashSet<string>(options.RedactedHeaders, StringComparer.OrdinalIgnoreCase);

        // If the JSON can't be parsed (e.g. a truncated body), catch "field": "value" patterns
        if (_fields.Count > 0)
        {
            var names = string.Join("|", _fields.Select(Regex.Escape));
            _jsonFallback = new Regex($"(\"(?:{names})\"\\s*:\\s*)(\"(?:[^\"\\\\]|\\\\.)*\"|[^,}}\\]\\s]+)",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
    }

    public bool IsMaskedHeader(string name) => _headers.Contains(name);

    public string MaskHeaderValue(string name, string value)
    {
        if (!IsMaskedHeader(name)) return value;
        // "Bearer xyz" → "Bearer ***" (the scheme stays visible)
        var space = value.IndexOf(' ');
        return space > 0 && name.Contains("Authorization", StringComparison.OrdinalIgnoreCase)
            ? value[..space] + " " + Mask
            : Mask;
    }

    public string? MaskQuery(string? query)
    {
        if (string.IsNullOrEmpty(query) || _fields.Count == 0) return query;
        return MaskPairs(query.TrimStart('?'), prefix: "?");
    }

    public string? MaskBody(string? body, string? contentType)
    {
        if (string.IsNullOrEmpty(body) || _fields.Count == 0) return body;
        var ct = contentType ?? string.Empty;

        if (ct.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var node = JsonNode.Parse(body);
                if (node is not null)
                {
                    MaskNode(node);
                    return node.ToJsonString(Compact);
                }
            }
            catch (JsonException)
            {
                // truncated or broken JSON: mask with a regex
            }
            return _jsonFallback?.Replace(body, m => m.Groups[1].Value + "\"" + Mask + "\"") ?? body;
        }

        if (ct.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            return MaskPairs(body, prefix: "");

        return _jsonFallback?.Replace(body, m => m.Groups[1].Value + "\"" + Mask + "\"") ?? body;
    }

    private void MaskNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (_fields.Contains(key) && obj[key] is not null)
                        obj[key] = Mask;
                    else if (obj[key] is { } child)
                        MaskNode(child);
                }
                break;
            case JsonArray array:
                foreach (var item in array)
                    if (item is not null) MaskNode(item);
                break;
        }
    }

    private string MaskPairs(string pairs, string prefix)
    {
        var parts = pairs.Split('&');
        for (var i = 0; i < parts.Length; i++)
        {
            var eq = parts[i].IndexOf('=');
            if (eq <= 0) continue;
            var key = Uri.UnescapeDataString(parts[i][..eq].Replace('+', ' '));
            if (_fields.Contains(key))
                parts[i] = parts[i][..(eq + 1)] + Mask;
        }
        return prefix + string.Join("&", parts);
    }
}
