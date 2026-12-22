namespace PermissionManager.Authorization;

/// <summary>
/// SuperAdmin only; not shown in the permission list and can't be granted to anyone.
/// The package's management API is protected with it; you can use it on your own controllers too.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class SuperAdminOnlyAttribute : Attribute
{
}
