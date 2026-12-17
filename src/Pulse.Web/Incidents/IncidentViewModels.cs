using Pulse.Web.Domain;

namespace Pulse.Web.Incidents;

public sealed record IncidentBoardViewModel(
    IReadOnlyList<IncidentSummaryViewModel> NeedingAttention,
    IReadOnlyList<IncidentSummaryViewModel> BeingWorkedOn,
    IReadOnlyList<IncidentSummaryViewModel> Resolved,
    DateTimeOffset GeneratedAt);

public sealed record IncidentSummaryViewModel(
    Guid Id,
    Guid CheckId,
    string SiteName,
    string Target,
    DateTimeOffset StartedAt,
    DateTimeOffset? ResolvedAt,
    ResolutionReason? ResolutionReason,
    ErrorKind? LastErrorKind,
    DateTimeOffset? AcknowledgedAt,
    string? AcknowledgedBy,
    TimeSpan Duration)
{
    public bool IsOpen => ResolvedAt is null;

    // What the reader is actually scanning for. An outage nobody has picked up is the only kind that
    // needs somebody to do something right now.
    public bool NeedsAttention => IsOpen && AcknowledgedAt is null;
}

public sealed record IncidentDetailViewModel(
    IncidentSummaryViewModel Incident,
    string What,
    DateTimeOffset? NotifiedAt,
    string? AcknowledgedNote,
    IReadOnlyList<IncidentEventViewModel> Timeline,
    IReadOnlyList<IncidentObservationViewModel> Observations);

// One line of the story, in the order it happened. The point of the page is that a person arriving
// after the fact can reconstruct what we knew and when we knew it.
public sealed record IncidentEventViewModel(DateTimeOffset At, string What, string Detail);

public sealed record IncidentObservationViewModel(
    DateTimeOffset At,
    CheckStatus Status,
    string What,
    bool WithinIncident);
