using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public sealed record Coverage(TimeSpan Measured, TimeSpan Downtime)
{
    public double? Percentage =>
        Measured <= TimeSpan.Zero ? null : (Measured - Downtime) / Measured * 100;
}

public static class Uptime
{
    // An observation vouches for the slot it opens and for nothing beyond it, so a stretch nobody
    // measured leaves the denominator entirely instead of being counted as downtime.
    public static Coverage Over(
        IEnumerable<(DateTimeOffset At, CheckStatus Status)> observations,
        DateTimeOffset from,
        DateTimeOffset to,
        TimeSpan slot)
    {
        var measured = TimeSpan.Zero;
        var downtime = TimeSpan.Zero;
        var covered = from;

        foreach (var (at, status) in observations.OrderBy(o => o.At))
        {
            var start = at > covered ? at : covered;
            var end = at + slot < to ? at + slot : to;

            if (end <= start)
            {
                continue;
            }

            measured += end - start;

            if (status is CheckStatus.Down)
            {
                downtime += end - start;
            }

            covered = end;
        }

        return new Coverage(measured, downtime);
    }
}
