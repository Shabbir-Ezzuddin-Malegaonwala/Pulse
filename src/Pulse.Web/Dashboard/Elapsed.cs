using System.Globalization;

namespace Pulse.Web.Dashboard;

public static class Elapsed
{
    public static string Since(DateTimeOffset at, DateTimeOffset now) =>
        now - at < TimeSpan.FromSeconds(10) ? "just now" : Describe(now - at) + " ago";

    public static string Describe(TimeSpan span)
    {
        var seconds = (long)Math.Max(span.TotalSeconds, 0);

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
