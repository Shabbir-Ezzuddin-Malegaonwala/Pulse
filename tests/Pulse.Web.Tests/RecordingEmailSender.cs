using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

internal sealed class RecordingEmailSender(bool fails = false) : IEmailSender
{
    public List<EmailMessage> Sent { get; } = [];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (fails)
        {
            throw new InvalidOperationException("The mail server refused the message.");
        }

        Sent.Add(message);

        return Task.CompletedTask;
    }
}
