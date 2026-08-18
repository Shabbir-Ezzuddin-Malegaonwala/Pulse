using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface INextRunCalculator
{
    DateTimeOffset NextRun(CheckSchedule schedule, Check check);
}
