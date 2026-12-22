using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace PermissionManager.Authorization;

public static class PermissionKey
{
    /// <summary>"Controller.Action", or "Area.Controller.Action" when there is an area.</summary>
    public static string From(ControllerActionDescriptor action)
    {
        action.RouteValues.TryGetValue("area", out var area);
        return string.IsNullOrEmpty(area)
            ? $"{action.ControllerName}.{action.ActionName}"
            : $"{area}.{action.ControllerName}.{action.ActionName}";
    }

    public static string? AreaOf(ControllerActionDescriptor action)
    {
        action.RouteValues.TryGetValue("area", out var area);
        return string.IsNullOrEmpty(area) ? null : area;
    }
}

public static class PmClaimTypes
{
    public const string UserId = "sub";
    public const string UserName = "name";

    /// <summary>Session id (Pm_Sessions.Id).</summary>
    public const string SessionId = "sid";
}

public static class ClaimsPrincipalExtensions
{
    public static int? GetPmUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirst(PmClaimTypes.UserId)?.Value;
        return int.TryParse(value, out var id) ? id : null;
    }

    /// <summary>The session the access token belongs to (null for older tokens).</summary>
    public static string? GetPmSessionId(this ClaimsPrincipal principal) =>
        principal.FindFirst(PmClaimTypes.SessionId)?.Value;
}
