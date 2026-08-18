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
}
