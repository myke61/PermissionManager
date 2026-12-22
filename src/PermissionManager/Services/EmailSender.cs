using System.Net;
using System.Net.Mail;
using PermissionManager.Options;

namespace PermissionManager.Services;

public sealed record PmEmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Email sender. The package includes a ready SMTP sender (o.UseSmtp(...)).
/// For SendGrid, Amazon SES etc. implement this interface and register it with o.UseEmailSender&lt;T&gt;()
/// or add it to DI yourself: services.AddScoped&lt;IPmEmailSender, MyEmailSender&gt;().
/// </summary>
public interface IPmEmailSender
{
    Task SendAsync(PmEmailMessage message, CancellationToken ct = default);
}

/// <summary>Sends through the application's own SMTP server.</summary>
internal sealed class SmtpEmailSender : IPmEmailSender
{
    private readonly SmtpSettings _smtp;

    public SmtpEmailSender(PermissionManagerOptions options)
    {
        _smtp = options.Smtp;
    }

    public async Task SendAsync(PmEmailMessage message, CancellationToken ct = default)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(_smtp.FromAddress!, _smtp.FromName ?? _smtp.FromAddress),
            Subject = message.Subject,
            Body = message.HtmlBody,
            IsBodyHtml = true
        };
        mail.To.Add(message.To);
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.TextBody, null, "text/plain"));

        using var client = new SmtpClient(_smtp.Host!, _smtp.Port)
        {
            EnableSsl = _smtp.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrEmpty(_smtp.UserName))
            client.Credentials = new NetworkCredential(_smtp.UserName, _smtp.Password);

        await client.SendMailAsync(mail, ct);
    }
}
