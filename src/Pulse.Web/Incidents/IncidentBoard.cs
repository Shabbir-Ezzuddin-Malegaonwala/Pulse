using Microsoft.EntityFrameworkCore;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Incidents;

public interface IIncidentBoard
{
    Task<IncidentBoardViewModel> BoardAsync(CancellationToken cancellationToken);

    Task<IncidentDetailViewModel?> DetailAsync(Guid incidentId, CancellationToken cancellationToken);

    Task<bool> AcknowledgeAsync(Guid incidentId, string who, string? note, CancellationToken cancellationToken);
}

// Where a person goes after the email. Until this existed an outage appeared on the dashboard, scrolled
// away as newer observations arrived, and left nowhere to answer "what broke, when, and what did we do
// about it" - which is most of what a monitoring product is for once something has actually broken.
public sealed class IncidentBoard(ApplicationDbContext context, TimeProvider timeProvider) : IIncidentBoard
{
    private const int _resolvedRows = 50;
    private const int _observationRows = 40;

    // An outage is bracketed by the observations either side of it. Reaching a little past both ends
    // is what lets the page show the last good reading before it broke and the first good one after.
    private static readonly TimeSpan _shoulder = TimeSpan.FromHours(1);

    public async Task<IncidentBoardViewModel> BoardAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        // Each group is asked for separately. Reading one bounded page and splitting it afterwards
        // meant a hundred open outages crowded the resolved ones out of the result entirely, and the
        // page then printed "no outage has ended yet" over a table full of them.
        // Unbounded on purpose, and bounded in fact: a unique index permits one open incident per
        // check, and checks are capped by the plan, so this cannot exceed the account's check limit.
        // Capping it would be the same mistake in the other direction - hiding outages that are live.
        // Longest-running first: the one that has been broken most of the day is the one to look at.
        var open = await RowsAsync(
            q => q.Where(i => i.ResolvedAt == null).OrderBy(i => i.StartedAt),
            int.MaxValue,
            now,
            cancellationToken);

        // Ordered by when they ENDED, not when they started. Ordering by start meant a week-long
        // outage that finished this morning fell off the list behind fifty shorter ones that began
        // more recently - the longest and most recent thing to have happened, missing.
        var resolved = await RowsAsync(
            q => q.Where(i => i.ResolvedAt != null).OrderByDescending(i => i.ResolvedAt),
            _resolvedRows,
            now,
            cancellationToken);

        return new IncidentBoardViewModel(
            [.. open.Where(r => r.NeedsAttention)],
            [.. open.Where(r => r.AcknowledgedAt is not null)],
            resolved,
            now);
    }

    public async Task<IncidentDetailViewModel?> DetailAsync(Guid incidentId, CancellationToken cancellationToken)
    {
        var incident = await context.Incidents
            .Where(i => i.Id == incidentId)
            .Select(i => new
            {
                i.Id,
                i.CheckId,
                SiteName = i.Check.Site.Name,
                i.Check.Kind,
                i.Check.Host,
                i.Check.Path,
                i.Check.Port,
                i.Check.FailureThreshold,
                i.Check.IntervalSeconds,
                i.StartedAt,
                i.ConfirmedAt,
                i.ResolvedAt,
                i.ResolutionReason,
                i.LastErrorKind,
                i.NotifiedAt,
                i.AcknowledgedAt,
                i.AcknowledgedBy,
                i.AcknowledgedNote,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (incident is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var target = Wording.CheckName(incident.Kind, incident.Host, incident.Path, incident.Port);
        var ended = incident.ResolvedAt ?? now;

        // Taken from each end rather than the newest forty. Ordering by newest and taking forty threw
        // away the pre-outage shoulder first - the last good reading before it broke, which is the one
        // row the comment above says this page exists to show. A long outage kept only its own tail.
        var half = _observationRows / 2;

        var before = await context.CheckResults
            .Where(r => r.CheckId == incident.CheckId
                && r.ScheduledFor >= incident.StartedAt - _shoulder
                && r.ScheduledFor < incident.StartedAt)
            .OrderByDescending(r => r.ScheduledFor)
            .Take(half)
            .Select(r => new { r.ScheduledFor, r.Status, r.ResponseMs, r.StatusCode, r.ErrorKind })
            .ToListAsync(cancellationToken);

        var after = await context.CheckResults
            .Where(r => r.CheckId == incident.CheckId
                && r.ScheduledFor >= incident.StartedAt
                && r.ScheduledFor <= ended + _shoulder)
            .OrderByDescending(r => r.ScheduledFor)
            .Take(half)
            .Select(r => new { r.ScheduledFor, r.Status, r.ResponseMs, r.StatusCode, r.ErrorKind })
            .ToListAsync(cancellationToken);

        var observations = after.Concat(before).ToList();

        var timeline = new List<IncidentEventViewModel>
        {
            new(incident.StartedAt,
                "First failure",
                "The outage is dated from here, not from when it was confirmed."),
        };

        if (incident.ConfirmedAt is DateTimeOffset confirmed)
        {
            timeline.Add(new IncidentEventViewModel(
                confirmed,
                "Confirmed as an outage",
                $"{incident.FailureThreshold} failures in a row, at {incident.IntervalSeconds} seconds apart."));
        }

        if (incident.NotifiedAt is DateTimeOffset notified)
        {
            timeline.Add(new IncidentEventViewModel(notified, "Alert sent", "Email to everyone on the account."));
        }

        if (incident.AcknowledgedAt is DateTimeOffset acknowledged)
        {
            timeline.Add(new IncidentEventViewModel(
                acknowledged,
                "Picked up by " + (incident.AcknowledgedBy ?? "somebody"),
                incident.AcknowledgedNote ?? string.Empty));
        }

        if (incident.ResolvedAt is DateTimeOffset resolved)
        {
            timeline.Add(new IncidentEventViewModel(
                resolved,
                "Ended",
                incident.ResolutionReason switch
                {
                    Domain.ResolutionReason.Recovered => "The address answered again.",
                    Domain.ResolutionReason.Disabled => "The check was turned off, so we stopped knowing.",
                    Domain.ResolutionReason.Deleted => "The check was removed.",
                    Domain.ResolutionReason.Maintenance => "Closed by a maintenance window.",
                    _ => "Closed by hand.",
                }));
        }

        return new IncidentDetailViewModel(
            Row(incident.Id, incident.CheckId, incident.SiteName, target, incident.StartedAt, incident.ResolvedAt,
                incident.ResolutionReason, incident.LastErrorKind, incident.AcknowledgedAt, incident.AcknowledgedBy, now),
            Wording.IncidentHeadline(incident.ResolvedAt is null, incident.LastErrorKind),
            incident.NotifiedAt,
            incident.AcknowledgedNote,
            [.. timeline.OrderBy(e => e.At)],
            [
                .. observations.Select(o => new IncidentObservationViewModel(
                    o.ScheduledFor,
                    o.Status,
                    Wording.Outcome(o.Status, o.ResponseMs, o.StatusCode, o.ErrorKind),
                    o.ScheduledFor >= incident.StartedAt && o.ScheduledFor <= ended)),
            ]);
    }

    public async Task<bool> AcknowledgeAsync(Guid incidentId, string who, string? note, CancellationToken cancellationToken)
    {
        var incident = await context.Incidents.FirstOrDefaultAsync(i => i.Id == incidentId, cancellationToken);

        // Acknowledging something already closed, or already picked up, is a no-op rather than an
        // error: two people opening the same alert at once is the normal case, not a mistake.
        if (incident is null || incident.ResolvedAt is not null || incident.AcknowledgedAt is not null)
        {
            return false;
        }

        incident.AcknowledgedAt = timeProvider.GetUtcNow();
        incident.AcknowledgedBy = who;
        incident.AcknowledgedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        await context.SaveChangesAsync(cancellationToken);

        return true;
    }

    // `now` is passed in rather than read again, so every duration on one board is measured from the
    // same instant as the stamp at the top of it.
    private async Task<List<IncidentSummaryViewModel>> RowsAsync(
        Func<IQueryable<Incident>, IQueryable<Incident>> which,
        int take,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var rows = await which(context.Incidents)
            .Take(take)
            .Select(i => new
            {
                i.Id,
                i.CheckId,
                SiteName = i.Check.Site.Name,
                i.Check.Kind,
                i.Check.Host,
                i.Check.Path,
                i.Check.Port,
                i.StartedAt,
                i.ResolvedAt,
                i.ResolutionReason,
                i.LastErrorKind,
                i.AcknowledgedAt,
                i.AcknowledgedBy,
            })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(i => Row(
                i.Id,
                i.CheckId,
                i.SiteName,
                Wording.CheckName(i.Kind, i.Host, i.Path, i.Port),
                i.StartedAt,
                i.ResolvedAt,
                i.ResolutionReason,
                i.LastErrorKind,
                i.AcknowledgedAt,
                i.AcknowledgedBy,
                now)),
        ];
    }

    private static IncidentSummaryViewModel Row(
        Guid id,
        Guid checkId,
        string siteName,
        string target,
        DateTimeOffset startedAt,
        DateTimeOffset? resolvedAt,
        ResolutionReason? reason,
        ErrorKind? errorKind,
        DateTimeOffset? acknowledgedAt,
        string? acknowledgedBy,
        DateTimeOffset now) =>
        new(id, checkId, siteName, target, startedAt, resolvedAt, reason, errorKind, acknowledgedAt,
            acknowledgedBy, (resolvedAt ?? now) - startedAt);
}
