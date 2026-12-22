namespace PermissionManager.Authorization;

/// <summary>
/// Open to every signed-in user; no permission check and not shown in the permission list.
/// (Use [AllowAnonymous] for public endpoints.)
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class SkipPermissionCheckAttribute : Attribute
{
}
