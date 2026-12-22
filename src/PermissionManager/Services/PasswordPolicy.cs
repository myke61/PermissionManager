using PermissionManager.Models;
using PermissionManager.Options;

namespace PermissionManager.Services;

/// <summary>Applies the password rules. On failure returns an ErrorResponse with a code that UIs can translate.</summary>
internal static class PasswordPolicy
{
    public static ErrorResponse? Validate(string? password, PasswordPolicySettings policy)
    {
        password ??= string.Empty;

        if (password.Length < policy.MinLength)
            return new ErrorResponse($"The password must be at least {policy.MinLength} characters.",
                new object[] { policy.MinLength }, "password_too_short");

        if (policy.RequireUppercase && !password.Any(char.IsUpper))
            return new ErrorResponse("The password must contain at least one upper-case letter.", Code: "password_requires_uppercase");

        if (policy.RequireLowercase && !password.Any(char.IsLower))
            return new ErrorResponse("The password must contain at least one lower-case letter.", Code: "password_requires_lowercase");

        if (policy.RequireDigit && !password.Any(char.IsDigit))
            return new ErrorResponse("The password must contain at least one digit.", Code: "password_requires_digit");

        if (policy.RequireNonAlphanumeric && password.All(char.IsLetterOrDigit))
            return new ErrorResponse("The password must contain at least one symbol (e.g. ! ? * .).", Code: "password_requires_symbol");

        return null;
    }
}
