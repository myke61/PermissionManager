using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PermissionManager.Authorization;

/// <summary>
/// Applied globally to every controller action.
/// Checks the user's "Controller.Action" permission.
/// </summary>
public sealed class PermissionAuthorizationFilter : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action)
            return;

        var (result, key) = await PermissionGate.CheckAsync(
            context.HttpContext, action.EndpointMetadata, () => PermissionKey.From(action));

        context.Result = result switch
        {
            GateResult.Allow => null,
            GateResult.Challenge => new ChallengeResult(),
            GateResult.SuperAdminOnly => new ObjectResult(PermissionGate.SuperAdminOnlyBody()) { StatusCode = StatusCodes.Status403Forbidden },
            _ => new ObjectResult(PermissionGate.ForbiddenBody(key)) { StatusCode = StatusCodes.Status403Forbidden }
        };
    }
}
