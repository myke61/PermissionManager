using System.Net.Mail;

namespace PermissionManager.Services;

internal static class EmailHelper
{
    /// <summary>null when empty, otherwise the trimmed, lower-case email.</summary>
    public static string? Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    public static bool IsValid(string email) =>
        MailAddress.TryCreate(email, out var address) &&
        string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);
}
