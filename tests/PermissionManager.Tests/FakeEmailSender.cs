using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using PermissionManager.Services;

namespace PermissionManager.Tests;

/// <summary>Gönderilen e-postaları bellekte tutar (SMTP yerine).</summary>
public sealed class FakeEmailSender : IPmEmailSender
{
    public ConcurrentQueue<PmEmailMessage> Messages { get; } = new();

    public Task SendAsync(PmEmailMessage message, CancellationToken ct = default)
    {
        Messages.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>E-postadaki bağlantıdan token'ı çıkarır (?reset=... ya da ?token=...).</summary>
    public static string ExtractToken(PmEmailMessage message)
    {
        var match = Regex.Match(message.TextBody, @"[?&](?:reset|token)=([^&\s]+)");
        Assert.True(match.Success, "E-postada sıfırlama bağlantısı bulunamadı.");
        return Uri.UnescapeDataString(match.Groups[1].Value);
    }

    public static string ExtractLink(PmEmailMessage message)
    {
        var match = Regex.Match(message.TextBody, @"https?://\S+");
        Assert.True(match.Success);
        return match.Value;
    }
}
