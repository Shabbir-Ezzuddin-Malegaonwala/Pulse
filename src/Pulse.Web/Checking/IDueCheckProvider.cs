using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface IDueCheckProvider
{
    Task<IReadOnlyList<CheckSchedule>> GetDueAsync(CancellationToken cancellationToken);

    // Returns false when somebody else already moved this schedule on. The claim is what makes a
    // slow check safe to run: the row is moved forward before the probe starts, so the next tick
    // cannot pick the same check up again while it is still running.
    Task<bool> ClaimAsync(CheckSchedule schedule, DateTimeOffset nextRunAt, CancellationToken cancellationToken);
}
