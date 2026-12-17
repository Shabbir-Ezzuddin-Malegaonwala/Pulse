namespace Pulse.Web.Checking;

public interface ICheckRunner
{
    // True when an observation was recorded. A slot that already has an answer is a silent no-op:
    // the probe is not made, the status does not move, and no incident or alert can be driven by
    // asking the same question twice.
    Task<bool> RunAsync(Guid checkId, DateTimeOffset scheduledFor, CancellationToken cancellationToken);

    // Runs the check against the slot it is currently inside, so pressing the button twice inside one
    // interval cannot produce two observations.
    Task<bool> RunNowAsync(Guid checkId, CancellationToken cancellationToken);
}
