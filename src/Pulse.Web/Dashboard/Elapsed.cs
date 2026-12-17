using System.Globalization;

namespace Pulse.Web.Dashboard;

public static class Elapsed
{
    public static string Since(DateTimeOffset at, DateTimeOffset now) =>
        now - at < TimeSpan.FromSeconds(10) ? "just now" : Describe(now - at) + " ago";

    public static string Describe(TimeSpan span)
    {
        var seconds = (long)Math.Max(span.TotalSeconds, 0);

        // Rounding a real measurement down to "0 seconds" reads as no data at all, which is a
        // different claim from the one the caller is making.
        if (seconds == 0 && span > TimeSpan.Zero)
        {
            return "under a second";
        }

        if (seconds < 90)
        {
            return Unit(seconds, "second");
        }

        if (seconds < 90 * 60)
        {
            return Unit(seconds / 60, "minute");
        }

        return seconds < 36 * 3600 ? Unit(seconds / 3600, "hour") : Unit(seconds / 86400, "day");
    }

    private static string Unit(long count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");
}
