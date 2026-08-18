namespace Pulse.Web.Notifications;

public sealed record EmailMessage(IReadOnlyList<string> To, string Subject, string Body);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
