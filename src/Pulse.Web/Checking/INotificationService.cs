namespace Pulse.Web.Checking;

public interface INotificationService
{
    Task NotifyAsync(IncidentChange change, CancellationToken cancellationToken);
}
