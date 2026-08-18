using System.Globalization;
using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public static class Rollup
{
    public static int Severity(CheckStatus status) => status switch
    {
        CheckStatus.Down => 4,
        CheckStatus.Degraded => 3,
        CheckStatus.Unknown or CheckStatus.Pending => 2,
        CheckStatus.Up => 1,
        _ => 0,
    };

    public static SiteCardViewModel ForSite(
        Guid siteId,
        string siteName,
        IReadOnlyList<CheckSnapshot> checks,
        DateTimeOffset now)
    {
        var enabled = checks.Where(c => c.IsEnabled).ToList();

        if (enabled.Count == 0)
        {
            return new SiteCardViewModel(siteId, siteName, CheckStatus.Unknown, 0, 0, null);
        }

        var considered = enabled.Where(c => Severity(c.Status) > 0).ToList();

        if (considered.Count == 0)
        {
            return new SiteCardViewModel(siteId, siteName, CheckStatus.Paused, 0, enabled.Count, null);
        }

        var worst = considered
            .OrderByDescending(c => Severity(c.Status))
            .ThenBy(c => c.EnteredStateAt)
            .First();

        var status = worst.Status is CheckStatus.Pending ? CheckStatus.Unknown : worst.Status;
        var cause = status is CheckStatus.Up
            ? null
            : new CauseViewModel(worst.CheckId, worst.CheckName, worst.Detail, now - worst.EnteredStateAt);

        return new SiteCardViewModel(
            siteId,
            siteName,
            status,
            enabled.Count(c => c.Status is CheckStatus.Up),
            enabled.Count,
            cause);
    }

    public static AvailabilityViewModel Availability(IReadOnlyList<SiteCardViewModel> sites)
    {
        var down = sites.Count(s => s.Status is CheckStatus.Down);
        var degraded = sites.Count(s => s.Status is CheckStatus.Degraded);
        var unknown = sites.Count(s => s.Status is CheckStatus.Unknown);
        var paused = sites.Count(s => s.Status is CheckStatus.Paused);
        var healthy = sites.Count(s => s.Status is CheckStatus.Up);

        var overall = sites.Count == 0
            ? CheckStatus.Unknown
            : sites.OrderByDescending(s => Severity(s.Status)).First().Status;

        return new AvailabilityViewModel(healthy, degraded, down, paused, overall, Headline());

        string Headline()
        {
            if (down > 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{down} {Sites(down)} down");
            }

            if (degraded > 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{degraded} {Sites(degraded)} degraded");
            }

            if (unknown > 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{unknown} {Sites(unknown)} not yet reporting");
            }

            if (healthy > 0)
            {
                return "All sites operational";
            }

            return paused > 0 ? "All sites paused" : "No sites are being monitored";
        }
    }

    private static string Sites(int count) => count == 1 ? "site" : "sites";
}
