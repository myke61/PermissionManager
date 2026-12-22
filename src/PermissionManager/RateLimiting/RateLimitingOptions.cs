namespace PermissionManager.RateLimiting;

/// <summary>What a limit is counted per.</summary>
public enum RateLimitKey
{
    /// <summary>Per user when signed in, per IP address otherwise (default).</summary>
    UserOrIp,

    /// <summary>A separate counter for each IP address.</summary>
    Ip,

    /// <summary>A separate counter for each user; anonymous requests fall back to the IP.</summary>
    User,

    /// <summary>One shared counter: all requests to the endpoint are counted together.</summary>
    Everyone
}

/// <summary>Counting algorithm.</summary>
public enum RateLimitAlgorithm
{
    /// <summary>Sliding window: counts requests in the last "Window", no sudden reset (default).</summary>
    SlidingWindow,

    /// <summary>Fixed window: the counter resets at the start of every "Window". The simplest.</summary>
    FixedWindow,

    /// <summary>Token bucket: allows a burst of up to PermitLimit; tokens refill gradually over the window.</summary>
    TokenBucket
}

/// <summary>A limit rule. E.g. 100 requests per minute per user or IP.</summary>
public sealed class RateLimitRule
{
    public RateLimitRule() { }

    public RateLimitRule(int permitLimit, TimeSpan window, RateLimitKey partitionBy = RateLimitKey.UserOrIp)
    {
        PermitLimit = permitLimit;
        Window = window;
        PartitionBy = partitionBy;
    }

    /// <summary>Requests allowed within the window.</summary>
    public int PermitLimit { get; set; } = 100;

    /// <summary>Window length.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);

    public RateLimitAlgorithm Algorithm { get; set; } = RateLimitAlgorithm.SlidingWindow;

    /// <summary>Number of segments the window is split into (sliding window and token bucket).</summary>
    public int SegmentsPerWindow { get; set; } = 6;

    /// <summary>Requests to queue instead of rejecting when the limit is reached (0 = 429 right away).</summary>
    public int QueueLimit { get; set; }

    public RateLimitKey PartitionBy { get; set; } = RateLimitKey.UserOrIp;

    internal void Validate(string name)
    {
        if (PermitLimit < 1 || Window <= TimeSpan.Zero || SegmentsPerWindow < 1 || QueueLimit < 0)
            throw new InvalidOperationException(
                $"PermissionManager: invalid rate limit '{name}' (PermitLimit ≥ 1, Window > 0, SegmentsPerWindow ≥ 1, QueueLimit ≥ 0 required).");
    }
}

/// <summary>
/// Rate limiting settings. Turned on with o.UseRateLimiting(r => ...).
/// </summary>
public sealed class RateLimitingOptions
{
    /// <summary>On? Off by default; o.UseRateLimiting() turns it on.</summary>
    public bool Enabled { get; set; }

    /// <summary>Global limit applied to every request. Default: 100 per minute per user or IP. null = no global limit.</summary>
    public RateLimitRule? Global { get; set; } = new(100, TimeSpan.FromMinutes(1));

    /// <summary>
    /// Separate, strict limit for login, token refresh, forgot password, password reset and password change
    /// (against brute force / password guessing). Default: 10 per minute per IP. null = off.
    /// </summary>
    public RateLimitRule? Auth { get; set; } = new(10, TimeSpan.FromMinutes(1), RateLimitKey.Ip);

    /// <summary>Named rules, used with [EnableRateLimiting("name")] or .RequireRateLimiting("name").</summary>
    public Dictionary<string, RateLimitRule> Policies { get; } = new(StringComparer.Ordinal);

    /// <summary>Path prefixes the global limit doesn't apply to (e.g. "/health").</summary>
    public List<string> ExcludedPaths { get; } = new();

    /// <summary>Sets the global limit. E.g. r.GlobalLimit(200, TimeSpan.FromMinutes(1)).</summary>
    public RateLimitingOptions GlobalLimit(int permitLimit, TimeSpan window, RateLimitKey partitionBy = RateLimitKey.UserOrIp,
        RateLimitAlgorithm algorithm = RateLimitAlgorithm.SlidingWindow)
    {
        Global = new RateLimitRule(permitLimit, window, partitionBy) { Algorithm = algorithm };
        return this;
    }

    /// <summary>Turns the global limit off (only named rules and the login limit apply).</summary>
    public RateLimitingOptions DisableGlobalLimit()
    {
        Global = null;
        return this;
    }

    /// <summary>Sets the limit of the login/password endpoints. E.g. r.AuthLimit(5, TimeSpan.FromMinutes(1)).</summary>
    public RateLimitingOptions AuthLimit(int permitLimit, TimeSpan window, RateLimitKey partitionBy = RateLimitKey.Ip)
    {
        Auth = new RateLimitRule(permitLimit, window, partitionBy);
        return this;
    }

    /// <summary>Turns off the separate limit of the login/password endpoints (the global limit still applies).</summary>
    public RateLimitingOptions DisableAuthLimit()
    {
        Auth = null;
        return this;
    }

    /// <summary>
    /// Adds a named rule. E.g. r.AddPolicy("reports", 10, TimeSpan.FromMinutes(1));
    /// Controller: [EnableRateLimiting("reports")]   Minimal API: .RequireRateLimiting("reports")
    /// </summary>
    public RateLimitingOptions AddPolicy(string name, int permitLimit, TimeSpan window,
        RateLimitKey partitionBy = RateLimitKey.UserOrIp, RateLimitAlgorithm algorithm = RateLimitAlgorithm.SlidingWindow)
    {
        Policies[name] = new RateLimitRule(permitLimit, window, partitionBy) { Algorithm = algorithm };
        return this;
    }

    /// <summary>Adds a named rule (with all settings).</summary>
    public RateLimitingOptions AddPolicy(string name, RateLimitRule rule)
    {
        Policies[name] = rule;
        return this;
    }

    /// <summary>Path prefix excluded from the global limit. E.g. r.Exclude("/health").</summary>
    public RateLimitingOptions Exclude(params string[] pathPrefixes)
    {
        ExcludedPaths.AddRange(pathPrefixes);
        return this;
    }

    internal void Validate()
    {
        if (!Enabled) return;
        Global?.Validate("Global");
        Auth?.Validate("Auth");
        foreach (var (name, rule) in Policies)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("PermissionManager: a rate limit rule name can't be empty.");
            if (name == PmRateLimitPolicies.Auth)
                throw new InvalidOperationException($"PermissionManager: the name '{PmRateLimitPolicies.Auth}' is used by the package.");
            rule.Validate(name);
        }
        foreach (var path in ExcludedPaths)
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/'))
                throw new InvalidOperationException($"PermissionManager: an excluded rate limit path must start with '/': '{path}'.");
    }
}

/// <summary>Rule names used by the package.</summary>
public static class PmRateLimitPolicies
{
    /// <summary>Login, refresh, forgot password, password reset and password change.</summary>
    public const string Auth = "pm-auth";
}
