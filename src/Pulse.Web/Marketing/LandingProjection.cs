using Pulse.Web.Dashboard;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Management;
using Pulse.Web.Status;

namespace Pulse.Web.Marketing;

public sealed class LandingProjection(IDashboardProjection dashboard, IStatusPageProjection status) : ILandingProjection
{
    private static readonly IReadOnlyList<PlanCardViewModel> _plans =
    [
        .. Enum.GetValues<PlanTier>()
            .Select(plan => new PlanCardViewModel(plan.ToString(), Plans.CheckLimit(plan), plan is PlanTier.Free)),
    ];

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

        return new LandingViewModel(demo, example, page?.WindowLabel ?? string.Empty, _plans);
    }
}
