using Pulse.Web.Dashboard;
using Pulse.Web.Status;

namespace Pulse.Web.Marketing;

public sealed record LandingViewModel(
    DashboardViewModel Demo,
    StatusCheckViewModel? UptimeExample,
    string UptimeWindowLabel,
    IReadOnlyList<PlanCardViewModel> Plans);

public sealed record PlanCardViewModel(string Name, int CheckLimit, bool IsDefault);
