using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public sealed record DashboardViewModel(
    Guid TenantId,
    AvailabilityViewModel Availability,
    MonitoringHealthViewModel Monitoring,
    IReadOnlyList<SiteCardViewModel> AffectedSites,
    IReadOnlyList<SiteCardViewModel> HealthySites,
    Feed<IncidentRowViewModel> RecentIncidents,
    Feed<ObservationRowViewModel> RecentObservations,
    DateTimeOffset? SeededBefore);

// Which rows are worth the reader's first glance is a question about what the rows mean, so it is
// answered here rather than by a Take(n) in the view, which cannot tell one row from another.
public sealed record Feed<T>(IReadOnlyList<T> Shown, IReadOnlyList<T> Rest)
{
    public int Total => Shown.Count + Rest.Count;

    // For asking what the feed holds. Rendering reads Shown and Rest, so the collapse still means something.
    public IEnumerable<T> All => Shown.Concat(Rest);
}

public sealed record AvailabilityViewModel(
    int Healthy,
    int Degraded,
    int Down,
    int Paused,
    CheckStatus Overall,
    string Headline);

public sealed record MonitoringHealthViewModel(
    DateTimeOffset? LastCycleAt,
    DateTimeOffset? LastSuccessfulCheckAt,
    // How many of this account's checks have reported at all since the monitor started - not how
    // many observations were taken. Counting observations meant scanning every one of them.
    int ChecksReportingSinceStartup,
    bool IsRunning);

public sealed record SiteCardViewModel(
    Guid Id,
    string Name,
    CheckStatus Status,
    int HealthyCount,
    int TotalCount,
    CauseViewModel? Cause);

// Duration is null when we cannot tell how long this has been going on - the dashboard reads a fixed
// window of observations, and a state older than that window has no knowable start from here. The view
// then says nothing rather than a confident wrong number.
public sealed record CauseViewModel(Guid CheckId, string CheckName, string Detail, TimeSpan? Duration);

public sealed record IncidentRowViewModel(
    Guid Id,
    DateTimeOffset At,
    string SiteName,
    string CheckName,
    string What,
    bool IsResolved);

public sealed record ObservationRowViewModel(
    DateTimeOffset At,
    string SiteName,
    string CheckName,
    string What,
    string? WhyNoIncident);
