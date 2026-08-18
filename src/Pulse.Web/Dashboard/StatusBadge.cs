using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public sealed record StatusBadge(string Label, string Tone);

public static class StatusBadges
{
    public static StatusBadge For(CheckStatus status) => status switch
    {
        CheckStatus.Down => new StatusBadge("Down", "down"),
        CheckStatus.Degraded => new StatusBadge("Degraded", "degraded"),
        CheckStatus.Up => new StatusBadge("Operational", "up"),
        CheckStatus.Paused => new StatusBadge("Paused", "paused"),
        CheckStatus.Maintenance => new StatusBadge("Maintenance", "paused"),
        _ => new StatusBadge("Not reporting", "unknown"),
    };
}
