using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class NextRunCalculator(TimeProvider timeProvider) : INextRunCalculator
{
    public DateTimeOffset NextRun(CheckSchedule schedule, Check check)
    {
        var interval = TimeSpan.FromSeconds(check.IntervalSeconds);
        // Advancing from the previous slot rather than from now keeps the sampling grid fixed when a run is late.
        var next = schedule.NextRunAt + interval;
        var now = timeProvider.GetUtcNow();

        if (next > now)
        {
            return next;
        }

        return next + (interval * (Math.Floor((now - next) / interval) + 1));
    }
}
