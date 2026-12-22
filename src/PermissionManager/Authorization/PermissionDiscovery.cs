using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;

namespace PermissionManager.Authorization;

/// <summary>A permission found in the application (a controller action or a minimal API endpoint).</summary>
internal sealed record DiscoveredPermission(
    string Key,
    string? Area,
    string Controller,
    string Action,
    string? HttpMethods,
    string? Route,
    string? DisplayName,
    string? Description,
    string? GroupDisplayName);

internal static class PermissionDiscovery
{
    /// <summary>Controller actions that need a permission (not AllowAnonymous / SkipPermissionCheck / SuperAdminOnly).</summary>
    public static IEnumerable<ControllerActionDescriptor> ProtectedActions(IActionDescriptorCollectionProvider provider) =>
        provider.ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .Where(a => !IsExempt(a.EndpointMetadata));

    /// <summary>All permissions: controllers + (when given) minimal APIs protected with RequirePermission.</summary>
    public static List<DiscoveredPermission> Discover(IActionDescriptorCollectionProvider actions, EndpointDataSource? endpoints)
    {
        var result = ProtectedActions(actions)
            .GroupBy(PermissionKey.From, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                var methods = g.SelectMany(a => a.ActionConstraints?.OfType<HttpMethodActionConstraint>()
                                                .SelectMany(c => c.HttpMethods) ?? Enumerable.Empty<string>());
                var routes = g.Select(a => a.AttributeRouteInfo?.Template);
                var display = g.SelectMany(a => a.EndpointMetadata.OfType<PermissionDisplayAttribute>()).LastOrDefault();
                var group = first.EndpointMetadata.OfType<PermissionGroupAttribute>().LastOrDefault();
                return new DiscoveredPermission(g.Key, PermissionKey.AreaOf(first), first.ControllerName, first.ActionName,
                    JoinDistinct(methods, ","), JoinDistinct(routes, " | "), display?.Name, display?.Description, group?.Name);
            })
            .ToList();

        if (endpoints is not null)
            result.AddRange(DiscoverMinimal(endpoints));

        return result
            .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static IEnumerable<DiscoveredPermission> DiscoverMinimal(EndpointDataSource endpoints) =>
        endpoints.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is null && !IsExempt(e.Metadata))
            .Select(e => (Endpoint: e, Key: MinimalKey(e)))
            .Where(x => x.Key is not null)
            .GroupBy(x => x.Key!, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First().Endpoint;
                var dot = g.Key.IndexOf('.');
                var controller = dot > 0 ? g.Key[..dot] : "Minimal";
                var action = dot > 0 ? g.Key[(dot + 1)..] : g.Key;
                var methods = g.SelectMany(x => x.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>());
                var routes = g.Select(x => x.Endpoint.RoutePattern.RawText?.TrimStart('/'));
                var display = g.Select(x => x.Endpoint.Metadata.GetMetadata<PermissionDisplayAttribute>()).LastOrDefault(d => d is not null);
                var group = first.Metadata.GetMetadata<PermissionGroupAttribute>();
                return new DiscoveredPermission(g.Key, null, Truncate(controller, 128), Truncate(action, 128),
                    JoinDistinct(methods, ","), JoinDistinct(routes, " | "), display?.Name, display?.Description, group?.Name);
            });

    /// <summary>
    /// Permission key of a minimal API endpoint. null without RequirePermission (not protected).
    /// The full key ("Reports.Daily") if one was given; otherwise prefix + "." + endpoint name (WithName) or "METHOD /path".
    /// </summary>
    public static string? MinimalKey(Endpoint endpoint)
    {
        var markers = endpoint.Metadata.GetOrderedMetadata<PermissionMetadata>();
        if (markers.Count == 0)
            return null;

        var full = markers.LastOrDefault(m => m.Permission is not null && m.Permission.Contains('.'));
        if (full is not null)
            return Truncate(full.Permission!, 256);

        var prefix = markers.LastOrDefault(m => m.Permission is not null)?.Permission ?? "Minimal";
        var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
        if (string.IsNullOrWhiteSpace(name))
        {
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>();
            var pattern = (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? endpoint.DisplayName ?? "endpoint";
            name = (string.Join(",", methods) + " /" + pattern.TrimStart('/')).Trim();
        }
        return Truncate(prefix + "." + name, 256);
    }

    public static HashSet<string> CurrentKeys(IActionDescriptorCollectionProvider actions, EndpointDataSource? endpoints) =>
        new(Discover(actions, endpoints).Select(d => d.Key), StringComparer.OrdinalIgnoreCase);

    /// <summary>Keys of SuperAdmin-only actions/endpoints (they can't be permissions).</summary>
    public static HashSet<string> SuperAdminOnlyKeys(IActionDescriptorCollectionProvider actions, EndpointDataSource? endpoints)
    {
        var keys = new HashSet<string>(
            actions.ActionDescriptors.Items
                .OfType<ControllerActionDescriptor>()
                .Where(a => a.EndpointMetadata.OfType<SuperAdminOnlyAttribute>().Any())
                .Select(PermissionKey.From),
            StringComparer.OrdinalIgnoreCase);

        if (endpoints is not null)
        {
            foreach (var e in endpoints.Endpoints.OfType<RouteEndpoint>())
            {
                if (e.Metadata.GetMetadata<SuperAdminOnlyAttribute>() is not null && MinimalKey(e) is { } key)
                    keys.Add(key);
            }
        }
        return keys;
    }

    private static bool IsExempt(IEnumerable<object> metadata) =>
        metadata.Any(m => m is IAllowAnonymous or SkipPermissionCheckAttribute or SuperAdminOnlyAttribute);

    private static string? JoinDistinct(IEnumerable<string?> values, string separator)
    {
        var joined = string.Join(separator, values.Where(v => !string.IsNullOrEmpty(v)).Distinct(StringComparer.OrdinalIgnoreCase));
        return joined.Length == 0 ? null : joined;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
