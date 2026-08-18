using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Pulse.Web.Notifications;

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value;

        using var client = new SmtpClient(settings.Host, settings.Port) { EnableSsl = settings.EnableSsl };

        if (!string.IsNullOrEmpty(settings.User))
        {
            client.Credentials = new NetworkCredential(settings.User, settings.Password);
        }

        using var mail = new MailMessage
        {
            From = new MailAddress(settings.FromAddress),
            Subject = message.Subject,
            Body = message.Body,
        };

        foreach (var recipient in message.To)
        {
            mail.To.Add(recipient);
        }

        await client.SendMailAsync(mail, cancellationToken);
    }
}
