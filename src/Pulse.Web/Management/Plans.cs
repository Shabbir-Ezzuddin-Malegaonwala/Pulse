using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public static class Plans
{
    public static int CheckLimit(PlanTier plan) => plan switch
    {
        PlanTier.Free => 10,
        PlanTier.Professional => 100,
        PlanTier.Enterprise => 1000,
        _ => throw new ArgumentOutOfRangeException(nameof(plan)),
    };

    // SPEC-01 D-04. The second tier lever, and the honest one: a thirty-second check costs us ten
    // times what a five-minute one does, in storage and in outbound requests. Nothing enforced this,
    // so a Free tenant could set thirty seconds and take ten times the capacity they were priced for.
    public static int MinimumIntervalSeconds(PlanTier plan) => plan switch
    {
        PlanTier.Free => 300,
        PlanTier.Professional => 60,
        PlanTier.Enterprise => 30,
        _ => throw new ArgumentOutOfRangeException(nameof(plan)),
    };

    // SPEC-01 D-04 and D-11. How far back observations are kept, and therefore what the plan actually
    // costs to serve: SPEC-08 measured 407 bytes a row, so this number is most of the price.
    public static TimeSpan Retention(PlanTier plan) => plan switch
    {
        PlanTier.Free => TimeSpan.FromDays(7),
        PlanTier.Professional => TimeSpan.FromDays(90),
        PlanTier.Enterprise => TimeSpan.FromDays(395),
        _ => throw new ArgumentOutOfRangeException(nameof(plan)),
    };
}
