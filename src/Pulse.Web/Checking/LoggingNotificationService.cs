using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;

namespace Pulse.Web.Checking;

public sealed partial class LoggingNotificationService(
    ApplicationDbContext context,
    TimeProvider timeProvider,
    ILogger<LoggingNotificationService> logger) : INotificationService
{
    public Task NotifyAsync(IncidentChange change, CancellationToken cancellationToken)
    {
        var notifiedAt = timeProvider.GetUtcNow();

        LogIncidentChange(logger, change.IncidentId, change.Kind);

        return context.Incidents
            .IgnoreQueryFilters()
            .Where(i => i.Id == change.IncidentId)
            .ExecuteUpdateAsync(i => i.SetProperty(x => x.NotifiedAt, notifiedAt), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Incident {IncidentId} {Kind}.")]
    private static partial void LogIncidentChange(ILogger logger, Guid incidentId, IncidentChangeKind kind);
}
