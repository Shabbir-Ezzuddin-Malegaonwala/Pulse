using Pulse.Web.Dashboard;
using Pulse.Web.Status;

namespace Pulse.Web.Marketing;

public sealed record LandingViewModel(
    DashboardViewModel Demo,
    StatusCheckViewModel? UptimeExample,
    string UptimeWindowLabel,
    IReadOnlyList<PlanDetail> Plans);
