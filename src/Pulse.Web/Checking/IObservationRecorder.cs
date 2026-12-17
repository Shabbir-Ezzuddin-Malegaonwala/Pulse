using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface IObservationRecorder
{
    // True when this observation was written, false when the slot already had an answer. Nothing
    // downstream - status, incidents, alerts - may act on an observation that was not recorded.
    Task<bool> RecordAsync(
        Check check,
        DateTimeOffset scheduledFor,
        DateTimeOffset observedAt,
        ProbeOutcome outcome,
        CancellationToken cancellationToken);
}
