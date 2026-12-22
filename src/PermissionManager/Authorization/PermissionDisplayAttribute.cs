namespace PermissionManager.Authorization;

/// <summary>
/// Human-readable name and description of a permission in the admin UI. Put it on an action (or, for minimal APIs,
/// use .WithPermissionDisplay(...) on the endpoint). E.g. [PermissionDisplay("Delete product", Description = "Deletes the product permanently")]
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class PermissionDisplayAttribute : Attribute
{
    public PermissionDisplayAttribute(string name)
    {
        Name = name;
    }

    public string Name { get; }
    public string? Description { get; set; }
}

/// <summary>
/// Human-readable name of a controller (permission group) in the admin UI. E.g. [PermissionGroup("Products")].
/// For minimal APIs use .WithPermissionGroup(...).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class PermissionGroupAttribute : Attribute
{
    public PermissionGroupAttribute(string name)
    {
        Name = name;
    }

    public string Name { get; }
}

/// <summary>Marks a minimal API endpoint as protected by a permission (.RequirePermission(...)).</summary>
public sealed class PermissionMetadata
{
    public PermissionMetadata(string? permission)
    {
        Permission = string.IsNullOrWhiteSpace(permission) ? null : permission.Trim();
    }

    /// <summary>Full key ("Reports.Daily") or group prefix ("Orders"). "Minimal" when empty.</summary>
    public string? Permission { get; }
}
