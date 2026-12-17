using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class CheckStateMachine : ICheckStateMachine
{
    public CheckTransition NextTransition(CheckSchedule schedule, ProbeOutcome outcome, Check check)
    {
        var from = schedule.LatestStatus;

        if (from is CheckStatus.Paused or CheckStatus.Maintenance)
        {
            return new CheckTransition(from, from, schedule.ConsecutiveFailures, false, false);
        }

        if (outcome.Status is CheckStatus.Down)
        {
            var failures = schedule.ConsecutiveFailures + 1;

            // An outage is a transition from working to not working. With no successful observation
            // behind it there is no working state to leave, so a failure here is far likelier to be a
            // refused probe or a mistyped address than customer-facing downtime. Calling that an
            // outage is the most damaging thing this product can do, because it is confidently wrong.
            if (schedule.LastSuccessAt is null)
            {
                return new CheckTransition(from, CheckStatus.Unknown, failures, false, false);
            }

            // At or past, not exactly at. Equality meant a streak that overshot the threshold never
            // crossed it - so lowering a threshold mid-outage, or pausing and resuming a failing
            // check, silently bought the customer permanent unbroken silence about a site that was
            // down. Opening the same incident twice is prevented where it belongs, in IncidentService,
            // which already looks for an open one before creating another.
            return new CheckTransition(from, outcome.Status, failures, failures >= check.FailureThreshold, false);
        }

        return new CheckTransition(from, outcome.Status, 0, false, from is CheckStatus.Down);
    }
}
