namespace Pulse.Web.Checking;

public interface ICheckRunner
{
    Task RunAsync(Guid checkId, DateTimeOffset scheduledFor, CancellationToken cancellationToken);
}
