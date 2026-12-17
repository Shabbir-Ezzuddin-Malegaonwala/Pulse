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

    // The grid runs both ways from NextRunAt in steps of one interval. This is the last point on it
    // at or before now - the slot the check is currently inside. Wall-clock time was used here, and
    // being sub-microsecond it made every press its own primary key: two presses, two observations,
    // and a contract that promised one.
    public DateTimeOffset CurrentSlot(CheckSchedule schedule, Check check)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(check);

        var interval = TimeSpan.FromSeconds(check.IntervalSeconds);
        var steps = Math.Floor((timeProvider.GetUtcNow() - schedule.NextRunAt) / interval);
        var slot = schedule.NextRunAt + (interval * steps);

        // A check created a minute ago has its first scheduled run still ahead of it, so the grid point
        // before that one falls before the check existed. Recording an observation there says we
        // watched the target at a time we were not watching it, and the uptime window - which starts at
        // the check's creation - then excludes the very reading the button just produced. The interval
        // a new check is inside began when it was created, so that is the slot. It does not move, so
        // pressing twice still produces one observation.
        return slot < check.CreatedAt ? check.CreatedAt : slot;
    }
}
