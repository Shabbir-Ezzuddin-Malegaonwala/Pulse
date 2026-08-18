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

            return new CheckTransition(from, outcome.Status, failures, failures == check.FailureThreshold, false);
        }

        return new CheckTransition(from, outcome.Status, 0, false, from is CheckStatus.Down);
    }
}
