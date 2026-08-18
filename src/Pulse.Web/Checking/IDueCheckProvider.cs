using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface IDueCheckProvider
{
    Task<IReadOnlyList<CheckSchedule>> GetDueAsync(CancellationToken cancellationToken);

    Task RescheduleAsync(CheckSchedule schedule, DateTimeOffset nextRunAt, CancellationToken cancellationToken);
}
