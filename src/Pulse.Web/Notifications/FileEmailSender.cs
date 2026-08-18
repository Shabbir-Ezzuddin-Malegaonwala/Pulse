using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;

namespace Pulse.Web.Notifications;

public sealed partial class FileEmailSender(
    IOptions<EmailOptions> options,
    IHostEnvironment environment,
    TimeProvider timeProvider,
    ILogger<FileEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var folder = Path.Combine(environment.ContentRootPath, settings.Directory);
        Directory.CreateDirectory(folder);

        var sentAt = timeProvider.GetUtcNow();
        var path = Path.Combine(
            folder,
            string.Create(CultureInfo.InvariantCulture, $"{sentAt.UtcDateTime:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.eml"));

        var eml = new StringBuilder()
            .Append("From: ").AppendLine(settings.FromAddress)
            .Append("To: ").AppendLine(string.Join(", ", message.To))
            .Append("Subject: ").AppendLine(message.Subject)
            .Append("Date: ").AppendLine(sentAt.UtcDateTime.ToString("r", CultureInfo.InvariantCulture))
            .AppendLine("MIME-Version: 1.0")
            .AppendLine("Content-Type: text/plain; charset=utf-8")
            .AppendLine()
            .AppendLine(message.Body)
            .ToString();

        await File.WriteAllTextAsync(path, eml, cancellationToken);

        LogWritten(logger, message.Subject, path);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote \"{Subject}\" to {Path}.")]
    private static partial void LogWritten(ILogger logger, string subject, string path);
}
