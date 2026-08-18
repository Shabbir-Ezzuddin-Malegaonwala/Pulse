using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public sealed record CheckDetailViewModel(
    Guid Id,
    Guid SiteId,
    string SiteName,
    string Target,
    CheckKind Kind,
    int IntervalSeconds,
    CheckStatus Status,
    bool IsEnabled,
    DateTimeOffset? LastCheckedAt,
    DateTimeOffset? LastSuccessAt,
    IReadOnlyList<UptimeRowViewModel> Uptime,
    IReadOnlyList<OutageRowViewModel> Outages,
    IReadOnlyList<ObservationDetailViewModel> Observations,
    DateTimeOffset? SeededBefore);

public sealed record UptimeRowViewModel(string Label, double? Percentage, TimeSpan Measured);

public sealed record OutageRowViewModel(DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt, TimeSpan Duration);

public sealed record ObservationDetailViewModel(
    DateTimeOffset At,
    CheckStatus Status,
    int? ResponseMs,
    int? StatusCode,
    ErrorKind? ErrorKind);
