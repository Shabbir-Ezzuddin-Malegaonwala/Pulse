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
            // The account has to still be active, not merely the check enabled. Suspension was paper
            // without this: an account the administrator had shut off went on hitting somebody's
            // website at its interval for ever. Unsolicited traffic to a third party after deciding
            // to stop serving them is harm done to someone who is not even our customer.
            .Where(s => s.NextRunAt <= now
                && s.Check.IsEnabled
                && context.Tenants.Any(t => t.Id == s.Check.TenantId && t.IsActive))
            .OrderBy(s => s.NextRunAt)
            .Take(50)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> ClaimAsync(
        CheckSchedule schedule,
        DateTimeOffset nextRunAt,
        CancellationToken cancellationToken)
    {
        // Written as a conditional update rather than by mutating the entity: the schedule was
        // loaded by a different scope's context and is not tracked here, so assigning to it and
        // calling SaveChanges would silently write nothing. Matching on the old NextRunAt also
        // makes the claim atomic - two workers cannot both win.
        var claimed = await context.CheckSchedules
            .IgnoreQueryFilters()
            .Where(s => s.CheckId == schedule.CheckId && s.NextRunAt == schedule.NextRunAt)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextRunAt, nextRunAt), cancellationToken);

        return claimed == 1;
    }
}
