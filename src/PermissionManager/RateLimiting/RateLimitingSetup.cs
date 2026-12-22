using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PermissionManager.Authorization;

namespace PermissionManager.RateLimiting;

/// <summary>Was app.UsePermissionManagerRateLimiting() called? (to warn when it's forgotten)</summary>
internal sealed class RateLimitingPipelineMarker
{
    public bool Added { get; set; }
}

internal static class RateLimitingSetup
{
    public static void Register(IServiceCollection services, RateLimitingOptions options)
    {
        services.AddSingleton<RateLimitingPipelineMarker>();
        if (options.Enabled)
            services.AddHostedService<RateLimitingStartupCheck>();

        services.AddRateLimiter(rl =>
        {
            rl.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rl.OnRejected = OnRejectedAsync;

            // The package's login endpoints use this name; it must exist even when rate limiting is off
            // (so a user calling their own UseRateLimiter() doesn't get a "policy not found" error).
            var auth = options.Enabled ? options.Auth : null;
            rl.AddPolicy(PmRateLimitPolicies.Auth, ctx => auth is null
                ? RateLimitPartition.GetNoLimiter("none")
                : Partition(auth, "auth|" + KeyFor(ctx, auth.PartitionBy)));

            if (!options.Enabled)
                return;

            foreach (var (name, rule) in options.Policies)
            {
                var policyName = name;
                var policyRule = rule;
                rl.AddPolicy(policyName, ctx => Partition(policyRule, policyName + "|" + KeyFor(ctx, policyRule.PartitionBy)));
            }

            if (options.Global is { } global)
            {
                var excluded = options.ExcludedPaths.ToArray();
                rl.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                {
                    foreach (var prefix in excluded)
                        if (ctx.Request.Path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
                            return RateLimitPartition.GetNoLimiter("excluded");
                    return Partition(global, "global|" + KeyFor(ctx, global.PartitionBy));
                });
            }
        });
    }

    internal static string KeyFor(HttpContext ctx, RateLimitKey by)
    {
        string Ip() => "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");

        switch (by)
        {
            case RateLimitKey.Everyone:
                return "all";
            case RateLimitKey.Ip:
                return Ip();
            default:
                var userId = ctx.User.Identity?.IsAuthenticated == true ? ctx.User.GetPmUserId() : null;
                return userId is null ? Ip() : "user:" + userId.Value;
        }
    }

    internal static RateLimitPartition<string> Partition(RateLimitRule rule, string key) => rule.Algorithm switch
    {
        RateLimitAlgorithm.FixedWindow => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rule.PermitLimit,
            Window = rule.Window,
            QueueLimit = rule.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true
        }),
        RateLimitAlgorithm.TokenBucket => RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = rule.PermitLimit,
            TokensPerPeriod = Math.Max(1, rule.PermitLimit / rule.SegmentsPerWindow),
            ReplenishmentPeriod = rule.Window / rule.SegmentsPerWindow,
            QueueLimit = rule.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true
        }),
        _ => RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = rule.PermitLimit,
            Window = rule.Window,
            SegmentsPerWindow = rule.SegmentsPerWindow,
            QueueLimit = rule.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true
        })
    };

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken ct)
    {
        var http = context.HttpContext;
        var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 60;

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        http.RequestServices.GetService<ILoggerFactory>()?
            .CreateLogger("PermissionManager.RateLimiting")
            .LogWarning("Rate limit exceeded: {Method} {Path} (IP {Ip}, user {User}); retry after {Seconds} s.",
                http.Request.Method, http.Request.Path.Value, http.Connection.RemoteIpAddress?.ToString() ?? "-",
                http.User.Identity?.Name ?? "-", seconds);

        await http.Response.WriteAsJsonAsync(new
        {
            error = "Too many requests",
            details = new[] { seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            code = "rate_limited",
            retryAfterSeconds = seconds
        }, ct);
    }
}

/// <summary>Warns when rate limiting is on but app.UsePermissionManagerRateLimiting() was forgotten.</summary>
internal sealed class RateLimitingStartupCheck : IHostedLifecycleService
{
    private readonly RateLimitingPipelineMarker _marker;
    private readonly ILogger<RateLimitingStartupCheck> _logger;

    public RateLimitingStartupCheck(RateLimitingPipelineMarker marker, ILogger<RateLimitingStartupCheck> logger)
    {
        _marker = marker;
        _logger = logger;
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (!_marker.Added)
            _logger.LogWarning(
                "PermissionManager: rate limiting is on (o.UseRateLimiting) but not active. " +
                "Add app.UsePermissionManagerRateLimiting(); after app.UseAuthentication(); in Program.cs.");
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
