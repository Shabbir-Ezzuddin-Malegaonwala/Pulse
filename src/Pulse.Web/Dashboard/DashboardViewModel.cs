using Pulse.Web.Domain;

namespace Pulse.Web.Dashboard;

public sealed record DashboardViewModel(
    Guid TenantId,
    AvailabilityViewModel Availability,
    MonitoringHealthViewModel Monitoring,
    IReadOnlyList<SiteCardViewModel> AffectedSites,
    IReadOnlyList<SiteCardViewModel> HealthySites,
    IReadOnlyList<IncidentRowViewModel> RecentIncidents,
    IReadOnlyList<ObservationRowViewModel> RecentObservations,
    DateTimeOffset? SeededBefore);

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
    int ChecksCompletedSinceStartup,
    bool IsRunning);

public sealed record SiteCardViewModel(
    Guid Id,
    string Name,
    CheckStatus Status,
    int HealthyCount,
    int TotalCount,
    CauseViewModel? Cause);

public sealed record CauseViewModel(Guid CheckId, string CheckName, string Detail, TimeSpan Duration);

public sealed record IncidentRowViewModel(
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
