using System.Net;

namespace PermissionManager.Services;

/// <summary>Password reset email templates (tr / en).</summary>
internal static class PasswordResetEmail
{
    public static PmEmailMessage Build(string language, string to, string userName, string link, int minutes, string appName)
    {
        var tr = language.StartsWith("tr", StringComparison.OrdinalIgnoreCase);

        var subject = tr ? $"{appName} – Şifre sıfırlama" : $"{appName} – Password reset";
        var hello = tr ? $"Merhaba {userName}," : $"Hello {userName},";
        var intro = tr
            ? "Hesabınız için bir şifre sıfırlama isteği aldık. Yeni şifrenizi belirlemek için aşağıdaki bağlantıyı kullanın."
            : "We received a request to reset the password for your account. Use the link below to set a new password.";
        var button = tr ? "Şifremi sıfırla" : "Reset my password";
        var expires = tr ? $"Bu bağlantı {minutes} dakika geçerlidir ve sadece bir kez kullanılabilir." : $"This link is valid for {minutes} minutes and can be used only once.";
        var ignore = tr
            ? "Bu isteği siz yapmadıysanız bu e-postayı yok sayabilirsiniz; şifreniz değişmez."
            : "If you didn't request this, you can ignore this email; your password won't change.";

        static string e(string? value) => WebUtility.HtmlEncode(value) ?? string.Empty;
        var html = $@"<!DOCTYPE html><html><body style=""margin:0;background:#f5f6f8;font-family:-apple-system,Segoe UI,Roboto,Arial,sans-serif;color:#101828"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr><td align=""center"" style=""padding:32px 16px"">
<table role=""presentation"" width=""100%"" style=""max-width:480px;background:#fff;border:1px solid #e4e7ec;border-radius:12px"" cellpadding=""0"" cellspacing=""0"">
<tr><td style=""padding:28px"">
<h1 style=""font-size:18px;margin:0 0 16px"">{e(appName)}</h1>
<p style=""margin:0 0 12px"">{e(hello)}</p>
<p style=""margin:0 0 20px;color:#475467"">{e(intro)}</p>
<p style=""margin:0 0 20px""><a href=""{e(link)}"" style=""display:inline-block;background:#3b5bdb;color:#fff;text-decoration:none;padding:10px 18px;border-radius:8px;font-weight:600"">{e(button)}</a></p>
<p style=""margin:0 0 8px;color:#667085;font-size:13px"">{e(expires)}</p>
<p style=""margin:0 0 16px;color:#667085;font-size:13px"">{e(ignore)}</p>
<p style=""margin:0;color:#98a2b3;font-size:12px;word-break:break-all"">{e(link)}</p>
</td></tr></table></td></tr></table></body></html>";

        var text = $"{hello}\n\n{intro}\n\n{link}\n\n{expires}\n{ignore}\n";
        return new PmEmailMessage(to, subject, html, text);
    }
}
