using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using PermissionManager.Authorization;
using PermissionManager.Data;
using PermissionManager.Entities;
using PermissionManager.Extensions;
using PermissionManager.Options;
using PermissionManager.RequestLogs;
using PermissionManager.Services;

// In this namespace so no extra using is needed in the application.
namespace Microsoft.Extensions.DependencyInjection
{
    public static class PermissionManagerServiceCollectionExtensions
    {
        /// <summary>
        /// Registers PermissionManager: DbContext, JWT auth, the global permission filter and the management API.
        /// </summary>
        public static IServiceCollection AddPermissionManager(
            this IServiceCollection services,
            Action<PermissionManagerOptions> configure)
        {
            var options = new PermissionManagerOptions();
            configure(options);
            options.Validate();

            services.AddSingleton(options);
            services.AddSingleton<PermissionManager.Security.PmEmailProtector>();
            services.AddSingleton<PermissionManager.Security.IPmEmailProtector>(sp => sp.GetRequiredService<PermissionManager.Security.PmEmailProtector>());
            if (options.EmailEncryption.Enabled && !options.RequestLogging.MaskedFields.Contains("email", StringComparer.OrdinalIgnoreCase))
                options.RequestLogging.MaskedFields.Add("email");   // encrypted emails must not appear in plain text in request logs
            services.AddDbContext<PermissionDbContext>(options.ConfigureDbContext);
            switch (options.CacheMode)
            {
                case PermissionCacheMode.Redis:
                    // The package's own Redis connection: doesn't override the application's IDistributedCache registration.
                    services.AddSingleton<IPermissionCache>(sp => new DistributedPermissionCache(
                        new RedisCache(Microsoft.Extensions.Options.Options.Create(new RedisCacheOptions
                        {
                            Configuration = options.RedisConnectionString,
                            InstanceName = options.RedisInstanceName
                        })),
                        options,
                        sp.GetRequiredService<ILogger<DistributedPermissionCache>>(),
                        ownsCache: true));
                    break;

                case PermissionCacheMode.Distributed:
                    services.AddSingleton<IPermissionCache>(sp => new DistributedPermissionCache(
                        sp.GetService<IDistributedCache>() ?? throw new InvalidOperationException(
                            "PermissionManager: UseDistributedCache() is selected but no IDistributedCache is registered in the application."),
                        options,
                        sp.GetRequiredService<ILogger<DistributedPermissionCache>>()));
                    break;

                default:
                    services.AddMemoryCache();
                    services.AddSingleton<IPermissionCache, MemoryPermissionCache>();
                    break;
            }
            services.AddScoped<IPermissionService, PermissionService>();
            services.AddSingleton<ITokenService, TokenService>();
            services.AddScoped<IRefreshTokenService, RefreshTokenService>();
            services.AddScoped<SessionService>();
            services.AddScoped<IPmSessionService>(sp => sp.GetRequiredService<SessionService>());
            services.AddHttpContextAccessor();
            services.AddScoped<IPmAuditLog, AuditLogWriter>();

            // Email sender: custom type > SMTP. If the application registered its own IPmEmailSender, that one is used.
            var requestLogging = options.RequestLogging;
            if (requestLogging.Enabled)
            {
                services.AddSingleton<RequestLogQueue>();
                services.AddHostedService<RequestLogWriterService>();
                services.AddTransient<IStartupFilter, RequestLoggingStartupFilter>();

                if (requestLogging.WriteToDatabase)
                {
                    services.AddDbContext<RequestLogDbContext>(requestLogging.ConfigureDbContext ?? options.ConfigureDbContext);
                    services.AddSingleton<IPmRequestLogSink, DatabaseRequestLogSink>();
                }
                if (requestLogging.WriteToLogger)
                    services.AddSingleton<IPmRequestLogSink, LoggerRequestLogSink>();
                foreach (var sinkType in requestLogging.SinkTypes)
                    services.AddSingleton(typeof(IPmRequestLogSink), sinkType);
            }

            if (options.EmailSenderType is { } senderType)
                services.AddScoped(typeof(IPmEmailSender), senderType);
            else if (options.Smtp.IsConfigured)
                services.TryAddSingleton<IPmEmailSender, SmtpEmailSender>();
            services.AddScoped<IPasswordHasher<PmUser>, PasswordHasher<PmUser>>();
            services.AddScoped<PermissionManagerInitializer>();
            services.AddHostedService<PermissionSyncHostedService>();
            services.AddScoped<PermissionAuthorizationFilter>();
            services.AddTransient<IStartupFilter, AdminUiStartupFilter>();
            services.AddTransient<IStartupFilter, ClientScriptStartupFilter>();
            PermissionManager.RateLimiting.RateLimitingSetup.Register(services, options.RateLimiting);

            var libraryAssembly = typeof(PermissionDbContext).Assembly;
            services
                .AddControllers(mvc =>
                {
                    mvc.Filters.AddService<PermissionAuthorizationFilter>();
                    if (options.HideSuperAdminOnlyFromApiDocs)
                        mvc.Conventions.Add(new SuperAdminOnlyApiExplorerConvention());
                })
                .ConfigureApplicationPartManager(apm =>
                {
                    var parts = apm.ApplicationParts
                        .Where(p => p is AssemblyPart ap && ap.Assembly == libraryAssembly)
                        .ToList();
                    foreach (var part in parts)
                        apm.ApplicationParts.Remove(part);

                    if (options.EnableManagementApi)
                        apm.ApplicationParts.Add(new AssemblyPart(libraryAssembly));
                });

            if (options.ConfigureJwtAuthentication)
            {
                services
                    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                    .AddJwtBearer(jwt =>
                    {
                        jwt.MapInboundClaims = false;
                        jwt.TokenValidationParameters = new TokenValidationParameters
                        {
                            ValidateIssuer = true,
                            ValidIssuer = options.Jwt.Issuer,
                            ValidateAudience = true,
                            ValidAudience = options.Jwt.Audience,
                            ValidateIssuerSigningKey = true,
                            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Jwt.SigningKey)),
                            ValidateLifetime = true,
                            ClockSkew = TimeSpan.FromMinutes(1),
                            NameClaimType = PmClaimTypes.UserName
                        };
                    });
            }

            services.AddAuthorization();
            return services;
        }
    }
}

namespace Microsoft.AspNetCore.Builder
{
    public static class PermissionManagerHostExtensions
    {
        /// <summary>
        /// Creates the tables, syncs controller/action permissions and creates the first admin.
        /// Call it after app.Build() and before app.Run().
        /// </summary>
        public static async Task InitializePermissionManagerAsync(this IHost host, CancellationToken ct = default)
        {
            using var scope = host.Services.CreateScope();
            var initializer = scope.ServiceProvider.GetRequiredService<PermissionManagerInitializer>();
            await initializer.InitializeAsync(ct);
        }

        /// <summary>
        /// Turns on rate limiting (if you enabled it with o.UseRateLimiting()).
        /// Call it AFTER app.UseAuthentication(); so limits can be counted per user.
        /// </summary>
        public static IApplicationBuilder UsePermissionManagerRateLimiting(this IApplicationBuilder app)
        {
            app.ApplicationServices.GetRequiredService<PermissionManager.RateLimiting.RateLimitingPipelineMarker>().Added = true;
            return app.UseRateLimiter();
        }
    }
}
