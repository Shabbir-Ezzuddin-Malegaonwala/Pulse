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
}
