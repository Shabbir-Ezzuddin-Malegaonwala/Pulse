using Pulse.Web.Dashboard;
using Pulse.Web.Domain;

namespace Pulse.Web.Status;

public sealed record StatusPageViewModel(
    Guid TenantId,
    string OrganisationName,
    AvailabilityViewModel Availability,
    IReadOnlyList<StatusSiteViewModel> Sites,
    IReadOnlyList<StatusIncidentViewModel> Incidents,
    string WindowLabel,
    DateTimeOffset? SeededBefore,
    DateTimeOffset GeneratedAt);

public sealed record StatusSiteViewModel(
    string Name,
    CheckStatus Status,
    IReadOnlyList<StatusCheckViewModel> Monitors);

public sealed record StatusCheckViewModel(
    string Target,
    CheckStatus Status,
    string Detail,
    double? UptimePercentage,
    TimeSpan Measured);

public sealed record StatusIncidentViewModel(
    string SiteName,
    string Target,
    DateTimeOffset StartedAt,
    DateTimeOffset ResolvedAt,
    TimeSpan Duration);
