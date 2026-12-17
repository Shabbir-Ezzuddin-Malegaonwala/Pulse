using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface INextRunCalculator
{
    DateTimeOffset NextRun(CheckSchedule schedule, Check check);

    // The slot a run started by hand belongs to. Every observation must land on the check's grid, or
    // "already recorded" cannot be decided and the same moment gets two answers.
    DateTimeOffset CurrentSlot(CheckSchedule schedule, Check check);
}
