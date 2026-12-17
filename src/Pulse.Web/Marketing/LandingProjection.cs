using Pulse.Web.Dashboard;
using Pulse.Web.Demo;
using Pulse.Web.Status;

namespace Pulse.Web.Marketing;

public sealed class LandingProjection(IDashboardProjection dashboard, IStatusPageProjection status) : ILandingProjection
{
    public async Task<LandingViewModel> BuildAsync(CancellationToken cancellationToken)
    {
        var demo = await dashboard.ForTenantAsync(DemoData.TenantId, cancellationToken);
        var page = await status.ForTenantAsync(DemoData.TenantId, cancellationToken);

        // The weakest measured figure, because the page's claim is that the number is defensible rather
        // than that it is flattering.
        var example = page?.Sites
            .SelectMany(site => site.Monitors)
            .Where(monitor => monitor.UptimePercentage is not null)
            .OrderBy(monitor => monitor.UptimePercentage)
            .FirstOrDefault();

        // The same figures the pricing page and the check form use. Two lists of plan limits is
        // how a landing page ends up advertising an interval the product refuses.
        return new LandingViewModel(demo, example, page?.WindowLabel ?? string.Empty, PlanDetail.All);
    }
}
