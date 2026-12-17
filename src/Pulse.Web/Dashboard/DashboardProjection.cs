using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Dashboard;

public sealed class DashboardProjection(
    DbContextOptions<ApplicationDbContext> options,
    MonitoringHeartbeat heartbeat,
    TimeProvider timeProvider) : IDashboardProjection
{
    private const int _historySamples = 120;
    private const int _observationRows = 12;
    private const int _incidentRows = 10;

    private static readonly TimeSpan _historyWindow = TimeSpan.FromDays(7);

    public async Task<DashboardViewModel> ForTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        // The demo is read by an anonymous visitor, so the tenant is passed in rather than read from a
        // claim; the filtered context still proves the read is confined to that tenant.
        await using var context = new ApplicationDbContext(options, new MutableTenantContext { TenantId = tenantId });

        var now = timeProvider.GetUtcNow();
        var since = now - _historyWindow;

        var sites = await context.Sites
            .Select(s => new { s.Id, s.Name })
            .ToListAsync(cancellationToken);

        var rows = await context.Checks
            .Select(c => new
            {
                c.Id,
                c.SiteId,
                SiteName = c.Site.Name,
                c.Kind,
                c.Host,
                c.Path,
                c.Port,
                c.IsEnabled,
                Status = context.CheckSchedules
                    .Where(s => s.CheckId == c.Id)
                    .Select(s => (CheckStatus?)s.LatestStatus)
                    .FirstOrDefault(),
                Recent = context.CheckResults
                    .Where(r => r.CheckId == c.Id)
                    // Ordered by the slot, not by the moment the row was written. The key that
                    // decides "already answered" is (CheckId, ScheduledFor), so ordering by
                    // anything else lets a retried or slow probe put the two into different
                    // orders - and it is the ordering the primary key already serves.
                    .OrderByDescending(r => r.ScheduledFor)
                    .Take(_historySamples)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var incidents = await context.Incidents
            .Where(i => i.ResolvedAt == null || i.ResolvedAt >= since)
            .Select(i => new { i.Id, i.CheckId, i.StartedAt, i.ResolvedAt, i.LastErrorKind })
            .ToListAsync(cancellationToken);

        // All three of these used to read CheckResult, whose only indexes are on CheckId and TenantId.
        // None of them filtered on an indexed column, so each was a scan of the tenant's entire
        // history - at the Professional ceiling roughly 2.7 GB of heap pages, three times per
        // dashboard load, through a 128 MB cache. The schedule table holds one row per check rather
        // than one per observation, and already carries the two facts that were being recomputed.
        var running = await context.CheckSchedules
            .Where(s => s.LastRunAt >= heartbeat.StartedAt)
            .CountAsync(cancellationToken);

        var lastSuccess = await context.CheckSchedules
            .MaxAsync(s => s.LastSuccessAt, cancellationToken);

        // Seeded history exists only where the demo seeder put it, so every other tenant paid for
        // this scan to be told what was already known about them: nothing was seeded.
        var seededBefore = tenantId == DemoData.TenantId
            ? await context.CheckResults
                .Where(r => r.ObservedFrom == DemoData.SeedOrigin)
                .MaxAsync(r => (DateTimeOffset?)r.CheckedAt, cancellationToken)
            : null;

        var checks = rows
            .Select(c => new CheckView(
                c.Id,
                c.SiteId,
                c.SiteName,
                Wording.CheckName(c.Kind, c.Host, c.Path, c.Port),
                c.Status ?? CheckStatus.Pending,
                c.IsEnabled,
                c.Recent))
            .ToList();

        var spans = incidents.ToLookup(i => i.CheckId, i => new Span(i.StartedAt, i.ResolvedAt));

        var cards = sites
            .Select(s => Rollup.ForSite(s.Id, s.Name, [.. checks.Where(c => c.SiteId == s.Id).Select(c => c.Snapshot(now))], now))
            .ToList();

        var observations = checks
            .SelectMany(c => c.Recent.Select(r => new Observation(r, c.SiteName, c.Name)))
            .OrderByDescending(o => o.Result.ScheduledFor)
            .ToList();

        return new DashboardViewModel(
            tenantId,
            Rollup.Availability(cards),
            new MonitoringHealthViewModel(heartbeat.LastCycleAt, lastSuccess, running, heartbeat.IsRunning),
            [.. cards.Where(c => c.Status is CheckStatus.Down or CheckStatus.Degraded or CheckStatus.Unknown)
                     .OrderByDescending(c => Rollup.Severity(c.Status))
                     .ThenBy(c => c.Name, StringComparer.Ordinal)],
            [.. cards.Where(c => c.Status is CheckStatus.Up or CheckStatus.Paused)
                     .OrderBy(c => c.Name, StringComparer.Ordinal)],
            Split(incidents
                .OrderByDescending(i => i.ResolvedAt ?? i.StartedAt)
                .Take(_incidentRows)
                .Select(i => new IncidentRowViewModel(
                    i.Id,
                    i.ResolvedAt ?? i.StartedAt,
                    checks.First(c => c.Id == i.CheckId).SiteName,
                    checks.First(c => c.Id == i.CheckId).Name,
                    i.ResolvedAt is DateTimeOffset resolved
                        ? $"Recovered after {Elapsed.Describe(resolved - i.StartedAt)}"
                        : $"Ongoing: {Wording.Outcome(CheckStatus.Down, null, null, i.LastErrorKind)}",
                    i.ResolvedAt is not null))),
            Observations(observations, spans),
            seededBefore);
    }

    private const int _atAGlance = 4;

    // A feed long enough to need collapsing is collapsed after the rows a reader takes in at a glance.
    private static Feed<T> Split<T>(IEnumerable<T> rows)
    {
        var all = rows.ToList();

        return new Feed<T>([.. all.Take(_atAGlance)], [.. all.Skip(_atAGlance)]);
    }

    // An unconfirmed failure is the one row that explains why Pulse did not raise an incident, so it is
    // shown even when newer rows would have pushed it out of view.
    private static Feed<ObservationRowViewModel> Observations(List<Observation> observations, ILookup<Guid, Span> spans)
    {
        var rows = Notable(observations, spans)
            .Select(o => new ObservationRowViewModel(
                o.Result.CheckedAt,
                o.SiteName,
                o.CheckName,
                Wording.Outcome(o.Result.Status, o.Result.ResponseMs, o.Result.StatusCode, o.Result.ErrorKind),
                WhyNoIncident(o.Result, spans[o.Result.CheckId])))
            .ToList();

        var feed = Split(rows);

        if (feed.Shown.Any(r => r.WhyNoIncident is not null))
        {
            return feed;
        }

        var unconfirmed = feed.Rest.FirstOrDefault(r => r.WhyNoIncident is not null);

        return unconfirmed is null
            ? feed
            : new Feed<ObservationRowViewModel>(
                [.. feed.Shown, unconfirmed],
                [.. feed.Rest.Where(r => r != unconfirmed)]);
    }

    // The confirmation rule is only legible when an unconfirmed failure is on screen, so the newest one is
    // kept even after the live feed has pushed it past the window.
    private static List<Observation> Notable(List<Observation> observations, ILookup<Guid, Span> spans)
    {
        var window = observations.Take(_observationRows).ToList();
        var unconfirmed = observations.Find(o => WhyNoIncident(o.Result, spans[o.Result.CheckId]) is not null);

        if (unconfirmed is null || window.Contains(unconfirmed))
        {
            return window;
        }

        window.Add(unconfirmed);

        return [.. window.OrderByDescending(o => o.Result.ScheduledFor)];
    }

    private static string? WhyNoIncident(CheckResult result, IEnumerable<Span> spans) =>
        result.Status is CheckStatus.Down
            && !spans.Any(s => s.StartedAt <= result.CheckedAt && (s.ResolvedAt is null || s.ResolvedAt >= result.CheckedAt))
                ? "Confirmation threshold not met"
                : null;

    private sealed record Span(DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt);

    private sealed record Observation(CheckResult Result, string SiteName, string CheckName);

    private sealed record CheckView(
        Guid Id,
        Guid SiteId,
        string SiteName,
        string Name,
        CheckStatus Status,
        bool IsEnabled,
        List<CheckResult> Recent)
    {
        public CheckSnapshot Snapshot(DateTimeOffset now) => new(
            Id,
            SiteId,
            SiteName,
            Name,
            Status,
            IsEnabled,
            Recent.Count == 0
                ? "No observations yet"
                : Wording.Outcome(Recent[0].Status, Recent[0].ResponseMs, Recent[0].StatusCode, Recent[0].ErrorKind),
            EnteredStateAt());

        // When this check entered the state it is in, or null when the window cannot say.
        //
        // Two ways it used to answer confidently and wrongly. A state older than the 120 observations
        // read here ran off the end of the list and the caller printed the window's edge as the start,
        // so a five-day outage was announced as two hours. And a check that has never answered carries
        // status Unknown while its rows all say Down - no row ever matched, the loop broke on the
        // first one, and the board said "for 0 seconds" for ever.
        private DateTimeOffset? EnteredStateAt()
        {
            var entered = default(DateTimeOffset?);

            foreach (var result in Recent)
            {
                if (result.Status != Status)
                {
                    return entered;
                }

                entered = result.ScheduledFor;
            }

            // Every observation in the window matched, so the state began before the window did and
            // this walk cannot say when. The incident board can, and does.
            return Recent.Count < _historySamples ? entered : null;
        }
    }
}
