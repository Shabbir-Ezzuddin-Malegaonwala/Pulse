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
    DateTimeOffset EnteredStateAt);
