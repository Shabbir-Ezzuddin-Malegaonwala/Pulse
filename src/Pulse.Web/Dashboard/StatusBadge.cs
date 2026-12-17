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
        // Two different situations that "Not reporting" ran together: one has not been measured yet,
        // the other has been measured and has never once answered. Only the second needs looking at.
        CheckStatus.Pending => new StatusBadge("Waiting", "unknown"),
        CheckStatus.Unknown => new StatusBadge("Never answered", "unknown"),
        _ => new StatusBadge("Not reporting", "unknown"),
    };
}
