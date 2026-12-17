using System.Globalization;
using Pulse.Web.Domain;
using Pulse.Web.Management;

namespace Pulse.Web.Marketing;

// One place where a plan's price and limits are stated, so the pricing page, the sign-up page and the
// refusal message a person meets on the check form cannot drift apart. Every figure here is the one
// the code enforces: the check limit comes from Plans.CheckLimit and the interval from
// Plans.MinimumIntervalSeconds, both of which are what CheckService actually applies.
public sealed record PlanDetail(
    PlanTier Tier,
    string Price,
    string Audience,
    int CheckLimit,
    int MinimumIntervalSeconds,
    string HistoryRetained,
    string StatusPages,
    string TeamMembers,
    bool Attribution,
    bool Webhooks,
    bool ScheduledReports,
    bool Available)
{
    public string Name => Tier.ToString();

    public string MinimumIntervalLabel => MinimumIntervalSeconds >= 60
        ? string.Create(CultureInfo.InvariantCulture, $"every {MinimumIntervalSeconds / 60} minutes")
        : string.Create(CultureInfo.InvariantCulture, $"every {MinimumIntervalSeconds} seconds");

    public string CheckLimitLabel => string.Create(CultureInfo.InvariantCulture, $"{CheckLimit} checks");

    public static IReadOnlyList<PlanDetail> All { get; } =
    [
        new(PlanTier.Free,
            Price: "₹0",
            Audience: "One site, and the habit of knowing.",
            CheckLimit: Plans.CheckLimit(PlanTier.Free),
            MinimumIntervalSeconds: Plans.MinimumIntervalSeconds(PlanTier.Free),
            HistoryRetained: "7 days",
            StatusPages: "1",
            TeamMembers: "1",
            Attribution: true,
            Webhooks: false,
            ScheduledReports: false,
            Available: true),

        new(PlanTier.Professional,
            Price: "₹1,499 / month",
            Audience: "A business whose customers notice when a page stops working.",
            CheckLimit: Plans.CheckLimit(PlanTier.Professional),
            MinimumIntervalSeconds: Plans.MinimumIntervalSeconds(PlanTier.Professional),
            HistoryRetained: "90 days",
            StatusPages: "5",
            TeamMembers: "5",
            Attribution: false,
            Webhooks: true,
            ScheduledReports: true,
            Available: false),

        new(PlanTier.Enterprise,
            Price: "₹5,999 / month",
            Audience: "An agency or platform answering for somebody else's uptime.",
            CheckLimit: Plans.CheckLimit(PlanTier.Enterprise),
            MinimumIntervalSeconds: Plans.MinimumIntervalSeconds(PlanTier.Enterprise),
            HistoryRetained: "13 months",
            StatusPages: "unlimited",
            TeamMembers: "unlimited",
            Attribution: false,
            Webhooks: true,
            ScheduledReports: true,
            Available: false),
    ];
}
