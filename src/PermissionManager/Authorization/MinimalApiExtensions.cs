using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.Authorization;
using PermissionManager.Options;

namespace PermissionManager.Authorization
{
    /// <summary>Permission check for minimal API endpoints (added by RequirePermission etc.).</summary>
    public sealed class PermissionEndpointFilter : IEndpointFilter
    {
        private const string CheckedKey = "__pm_permission_checked";

        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var http = context.HttpContext;

            // Added to both the group and the endpoint: check only once
            if (http.Items.ContainsKey(CheckedKey))
                return await next(context);
            http.Items[CheckedKey] = true;

            var endpoint = http.GetEndpoint();
            var metadata = endpoint?.Metadata ?? (IEnumerable<object>)Array.Empty<object>();
            var (result, key) = await PermissionGate.CheckAsync(
                http, metadata, () => endpoint is null ? null : PermissionDiscovery.MinimalKey(endpoint));

            return result switch
            {
                GateResult.Allow => await next(context),
                GateResult.Challenge => Results.Challenge(),
                GateResult.SuperAdminOnly => Results.Json(PermissionGate.SuperAdminOnlyBody(), statusCode: StatusCodes.Status403Forbidden),
                _ => Results.Json(PermissionGate.ForbiddenBody(key), statusCode: StatusCodes.Status403Forbidden)
            };
        }
    }
}

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>
    /// PermissionManager extensions for minimal APIs.
    /// <code>
    /// var orders = app.MapGroup("/api/orders").RequirePermission("Orders").WithPermissionGroup("Orders");
    /// orders.MapGet("/", ...).WithName("GetAll").WithPermissionDisplay("List orders");   // permission: Orders.GetAll
    /// app.MapGet("/api/reports/daily", ...).RequirePermission("Reports.Daily");          // permission: Reports.Daily
    /// </code>
    /// </summary>
    public static class PermissionEndpointConventionBuilderExtensions
    {
        /// <summary>
        /// Protects the endpoint (or every endpoint in the group) with a permission. It shows up in the admin UI automatically.
        /// permission: a full key such as "Orders.Export", or a group prefix such as "Orders"
        /// (key = prefix + "." + endpoint name (WithName) or "METHOD /path"). When empty the prefix is "Minimal".
        /// </summary>
        public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string? permission = null)
            where TBuilder : IEndpointConventionBuilder
        {
            builder.WithMetadata(new PermissionMetadata(permission));
            builder.AddEndpointFilter<TBuilder, PermissionEndpointFilter>();
            return builder;
        }

        /// <summary>Open to any signed-in user; no permission check (an exception inside a protected group).</summary>
        public static TBuilder SkipPermissionCheck<TBuilder>(this TBuilder builder)
            where TBuilder : IEndpointConventionBuilder
        {
            builder.WithMetadata(new SkipPermissionCheckAttribute());
            builder.AddEndpointFilter<TBuilder, PermissionEndpointFilter>();
            return builder;
        }

        /// <summary>SuperAdmin only; not shown in the permission list nor (when the option is on) in Swagger.</summary>
        public static TBuilder SuperAdminOnly<TBuilder>(this TBuilder builder)
            where TBuilder : IEndpointConventionBuilder
        {
            builder.WithMetadata(new SuperAdminOnlyAttribute());
            builder.Add(endpoint =>
            {
                var options = endpoint.ApplicationServices.GetService<PermissionManagerOptions>();
                if (options?.HideSuperAdminOnlyFromApiDocs != false)
                    endpoint.Metadata.Add(new ExcludeFromDescriptionAttribute());
            });
            builder.AddEndpointFilter<TBuilder, PermissionEndpointFilter>();
            return builder;
        }

        /// <summary>Human-readable name and description of the permission in the admin UI.</summary>
        public static TBuilder WithPermissionDisplay<TBuilder>(this TBuilder builder, string name, string? description = null)
            where TBuilder : IEndpointConventionBuilder
        {
            builder.WithMetadata(new PermissionDisplayAttribute(name) { Description = description });
            return builder;
        }

        /// <summary>Human-readable name of the permission group in the admin UI.</summary>
        public static TBuilder WithPermissionGroup<TBuilder>(this TBuilder builder, string name)
            where TBuilder : IEndpointConventionBuilder
        {
            builder.WithMetadata(new PermissionGroupAttribute(name));
            return builder;
        }
    }
}
