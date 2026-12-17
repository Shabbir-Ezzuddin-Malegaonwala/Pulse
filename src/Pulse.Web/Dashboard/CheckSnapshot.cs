using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public sealed record CheckSnapshot(
    Guid CheckId,
    Guid SiteId,
    string SiteName,
    string CheckName,
    CheckStatus Status,
    bool IsEnabled,
    string Detail,
    // Null when we cannot tell. The walk that finds it only sees the last 120 observations, so an
    // outage older than that window has no knowable start from here - and saying "for 2 hours" about
    // something five days old is worse than saying nothing.
    DateTimeOffset? EnteredStateAt);
