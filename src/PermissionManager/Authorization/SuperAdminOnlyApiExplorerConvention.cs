using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace PermissionManager.Authorization;

/// <summary>
/// Hides [SuperAdminOnly] controllers and actions from API docs (Swagger / OpenAPI).
/// The endpoints keep working; they are just not listed in the docs.
/// </summary>
internal sealed class SuperAdminOnlyApiExplorerConvention : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        foreach (var controller in application.Controllers)
        {
            var controllerIsAdminOnly = controller.Attributes.OfType<SuperAdminOnlyAttribute>().Any();
            if (controllerIsAdminOnly)
                controller.ApiExplorer.IsVisible = false;

            foreach (var action in controller.Actions)
            {
                if (controllerIsAdminOnly || action.Attributes.OfType<SuperAdminOnlyAttribute>().Any())
                    action.ApiExplorer.IsVisible = false;
            }
        }
    }
}
