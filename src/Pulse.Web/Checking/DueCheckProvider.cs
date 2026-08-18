using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class DueCheckProvider(ApplicationDbContext context, TimeProvider timeProvider) : IDueCheckProvider
{
    public async Task<IReadOnlyList<CheckSchedule>> GetDueAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        // Scheduling spans every tenant, so it uses the documented IgnoreQueryFilters escape hatch.
        return await context.CheckSchedules
            .IgnoreQueryFilters()
            .Include(s => s.Check)
            .Where(s => s.NextRunAt <= now && s.Check.IsEnabled)
            .OrderBy(s => s.NextRunAt)
            .Take(50)
            .ToListAsync(cancellationToken);
    }

    public Task RescheduleAsync(CheckSchedule schedule, DateTimeOffset nextRunAt, CancellationToken cancellationToken)
    {
        schedule.NextRunAt = nextRunAt;

        return context.SaveChangesAsync(cancellationToken);
    }
}
