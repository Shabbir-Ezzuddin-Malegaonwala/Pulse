using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface IObservationRecorder
{
    Task RecordAsync(
        Check check,
        DateTimeOffset scheduledFor,
        DateTimeOffset observedAt,
        ProbeOutcome outcome,
        CancellationToken cancellationToken);
}
