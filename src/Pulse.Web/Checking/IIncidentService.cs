using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface IIncidentService
{
    Task<IncidentChange?> ApplyAsync(
        Check check,
        CheckTransition transition,
        ErrorKind? errorKind,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken);

    // Closes an open incident for a reason that is not recovery. An incident is a statement that a
    // target is down NOW; once we stop looking, we no longer know that, and leaving it open puts a
    // permanent outage on the board with nothing that can ever close it.
    Task CloseAsync(Guid checkId, ResolutionReason reason, DateTimeOffset at, CancellationToken cancellationToken);
}
