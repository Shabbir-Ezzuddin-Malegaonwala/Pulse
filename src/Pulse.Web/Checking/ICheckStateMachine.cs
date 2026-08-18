using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface ICheckStateMachine
{
    CheckTransition NextTransition(CheckSchedule schedule, ProbeOutcome outcome, Check check);
}
