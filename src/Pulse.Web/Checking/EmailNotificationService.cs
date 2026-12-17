using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Notifications;

namespace Pulse.Web.Checking;

public sealed partial class EmailNotificationService(
    ApplicationDbContext context,
    IEmailSender sender,
    IOptions<EmailOptions> options,
    TimeProvider timeProvider,
    ILogger<EmailNotificationService> logger) : INotificationService
{
    public async Task NotifyAsync(IncidentChange change, CancellationToken cancellationToken)
    {
        var notifiedAt = timeProvider.GetUtcNow();

        LogIncidentChange(logger, change.IncidentId, change.Kind);

        // Stamping the incident runs from the scheduler, which belongs to no tenant. The row is
        // addressed by its own id, so the filter would only prevent finding it.
        await context.Incidents
            .IgnoreQueryFilters()
            .Where(i => i.Id == change.IncidentId)
            .ExecuteUpdateAsync(i => i.SetProperty(x => x.NotifiedAt, notifiedAt), cancellationToken);

        // The observation is already committed. An unreachable mail server must not undo it, and
        // must not take down the scheduler loop that is about to measure the next check.
        try
        {
            await SendAsync(change, notifiedAt, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendFailed(logger, ex, change.IncidentId);
        }
    }

    private async Task SendAsync(IncidentChange change, DateTimeOffset notifiedAt, CancellationToken cancellationToken)
    {
        // Alerting runs from the scheduler, which belongs to no tenant, so it uses the documented
        // IgnoreQueryFilters escape hatch for both the incident and the people to tell about it.
        var alert = await context.Incidents
            .IgnoreQueryFilters()
            .Where(i => i.Id == change.IncidentId)
            .Select(i => new
            {
                i.TenantId,
                i.CheckId,
                i.StartedAt,
                i.ResolvedAt,
                i.LastErrorKind,
                SiteName = i.Check.Site.Name,
                i.Check.Kind,
                i.Check.Host,
                i.Check.Path,
                i.Check.Port,
                StatusCode = context.CheckResults
                    .Where(r => r.CheckId == i.CheckId && r.Status == CheckStatus.Down)
                    .OrderByDescending(r => r.ScheduledFor)
                    .Select(r => r.StatusCode)
                    .FirstOrDefault(),
            })
            .FirstAsync(cancellationToken);

        // Also from the scheduler, so the filter is off - and the tenant is therefore re-applied by
        // hand, from the incident's own tenant. Losing this Where would mail every account on the
        // system, so it is the single most important predicate in this file.
        var recipients = await context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == alert.TenantId && u.Email != null)
            .Select(u => u.Email!)
            .ToListAsync(cancellationToken);

        if (recipients.Count == 0)
        {
            return;
        }

        var target = Wording.CheckName(alert.Kind, alert.Host, alert.Path, alert.Port);
        var failure = Wording.Outcome(CheckStatus.Down, null, alert.StatusCode, alert.LastErrorKind);
        var until = alert.ResolvedAt ?? notifiedAt;
        var outage = Elapsed.Describe(until - alert.StartedAt);
        var link = options.Value.BaseUrl.TrimEnd('/') + "/checks/" + alert.CheckId.ToString();

        var message = change.Kind is IncidentChangeKind.Resolved
            ? new EmailMessage(
                recipients,
                string.Create(CultureInfo.InvariantCulture, $"[Pulse] RECOVERED: {alert.SiteName} {target}"),
                string.Create(CultureInfo.InvariantCulture, $"""
                    {target} on {alert.SiteName} is responding again.

                    Last failure: {failure}
                    Started:      {alert.StartedAt.UtcDateTime:u}
                    Recovered:    {until.UtcDateTime:u}
                    Total outage: {outage}

                    {link}
                    """))
            : new EmailMessage(
                recipients,
                string.Create(CultureInfo.InvariantCulture, $"[Pulse] DOWN: {alert.SiteName} {target}"),
                string.Create(CultureInfo.InvariantCulture, $"""
                    {target} on {alert.SiteName} is down.

                    Failure:  {failure}
                    Started:  {alert.StartedAt.UtcDateTime:u}
                    Down for: {outage}

                    {link}
                    """));

        await sender.SendAsync(message, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Incident {IncidentId} {Kind}.")]
    private static partial void LogIncidentChange(ILogger logger, Guid incidentId, IncidentChangeKind kind);

    [LoggerMessage(Level = LogLevel.Error, Message = "Alert for incident {IncidentId} could not be sent.")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, Guid incidentId);
}
