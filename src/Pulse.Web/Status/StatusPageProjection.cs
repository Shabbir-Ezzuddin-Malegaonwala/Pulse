using Microsoft.EntityFrameworkCore;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Status;

public sealed class StatusPageProjection(
    DbContextOptions<ApplicationDbContext> options,
    TimeProvider timeProvider) : IStatusPageProjection
{
    private const int _incidentRows = 10;

    private static readonly TimeSpan _window = TimeSpan.FromDays(90);

    public async Task<StatusPageViewModel?> ForTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        // An anonymous visitor names the tenant in the URL, so the filtered context is what confines the
        // read to it; nothing here is taken from a claim.
        await using var context = new ApplicationDbContext(options, new MutableTenantContext { TenantId = tenantId });

        var organisation = await context.Tenants
            .Where(t => t.Id == tenantId && t.IsActive)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(cancellationToken);

        if (organisation is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();

        var rows = await context.Checks
            .Where(c => c.IsPublic)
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
                c.IntervalSeconds,
                c.CreatedAt,
                Status = context.CheckSchedules
                    .Where(s => s.CheckId == c.Id)
                    .Select(s => (CheckStatus?)s.LatestStatus)
                    .FirstOrDefault(),

                // Whether this address has ever once answered. Without it the page printed "0%" beside
                // a badge reading "Never answered" - two contradictory claims on the same row.
                EverAnswered = context.CheckSchedules
                    .Where(s => s.CheckId == c.Id)
                    .Select(s => s.LastSuccessAt != null)
                    .FirstOrDefault(),
                Latest = context.CheckResults
                    .Where(r => r.CheckId == c.Id)
                    // Ordered by the slot, not by the moment the row was written. The key that
                    // decides "already answered" is (CheckId, ScheduledFor), so ordering by
                    // anything else lets a retried or slow probe put the two into different
                    // orders - and it is the ordering the primary key already serves.
                    .OrderByDescending(r => r.ScheduledFor)
                    .Select(r => new { r.CheckedAt, r.Status, r.ResponseMs, r.StatusCode, r.ErrorKind })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var ids = rows.ConvertAll(r => r.Id);
        var earliest = now - _window;

        // Grouped in the database rather than walked in memory. Every public check's ninety days of
        // observations is ~648,000 rows at the Professional ceiling and unbounded above it, on a route
        // an anonymous visitor can request as often as they like. This returns one row per check per
        // status - at most a few dozen - and leaves the reading of them to Uptime, which is where the
        // rule lives.
        var totals = await context.CheckResults
            .Where(r => ids.Contains(r.CheckId) && r.ScheduledFor >= earliest && r.ScheduledFor < now)
            .GroupBy(r => new { r.CheckId, r.Status })
            .Select(g => new
            {
                g.Key.CheckId,
                g.Key.Status,
                Seconds = g.Sum(r => (long)r.IntervalSeconds),
            })
            .ToListAsync(cancellationToken);

        var incidents = await context.Incidents
            // Bounded to the same ninety days the rest of this page announces. It was not, so a
            // two-year-old outage could appear under a heading claiming ninety days of history.
            .Where(i => ids.Contains(i.CheckId) && i.ResolvedAt != null && i.ResolvedAt >= earliest)
            .OrderByDescending(i => i.ResolvedAt)
            .Take(_incidentRows)
            .Select(i => new { i.CheckId, i.StartedAt, ResolvedAt = i.ResolvedAt!.Value })
            .ToListAsync(cancellationToken);

        var seededBefore = await context.CheckResults
            .Where(r => ids.Contains(r.CheckId) && r.ObservedFrom == DemoData.SeedOrigin)
            .MaxAsync(r => (DateTimeOffset?)r.CheckedAt, cancellationToken);

        var measured = totals.ToLookup(t => t.CheckId, t => (t.Status, TimeSpan.FromSeconds(t.Seconds)));

        var monitors = rows.ConvertAll(c =>
        {
            // A window reaching back past the check's creation is not 100% available, it is unmeasured.
            var from = now - _window < c.CreatedAt ? c.CreatedAt : now - _window;

            // The label is the ninety days this page announces; the measurable span is how much of it
            // the check has existed for. They are different numbers and the guard needs the first.
            var coverage = Uptime.FromTotals(measured[c.Id], label: _window, measurable: now - from, everAnswered: c.EverAnswered);
            var target = Wording.CheckName(c.Kind, c.Host, c.Path, c.Port);
            var latest = c.Status ?? CheckStatus.Pending;
            var detail = c.Latest is null
                ? "No observations yet"
                : Wording.Outcome(c.Latest.Status, c.Latest.ResponseMs, c.Latest.StatusCode, c.Latest.ErrorKind);

            return new
            {
                c.Id,
                c.SiteId,
                c.SiteName,
                Snapshot = new CheckSnapshot(
                    c.Id,
                    c.SiteId,
                    c.SiteName,
                    target,
                    latest,
                    c.IsEnabled,
                    detail,
                    c.Latest?.CheckedAt ?? c.CreatedAt),
                Row = new StatusCheckViewModel(
                    target,
                    c.IsEnabled ? latest : CheckStatus.Paused,
                    detail,
                    coverage.Percentage,
                    coverage.Measured),
            };
        });

        var cards = monitors
            .GroupBy(m => new { m.SiteId, m.SiteName })
            .Select(g => new
            {
                Card = Rollup.ForSite(g.Key.SiteId, g.Key.SiteName, [.. g.Select(m => m.Snapshot)], now),
                Rows = g.Select(m => m.Row).OrderBy(r => r.Target, StringComparer.Ordinal).ToList(),
            })
            .OrderByDescending(g => Rollup.Severity(g.Card.Status))
            .ThenBy(g => g.Card.Name, StringComparer.Ordinal)
            .ToList();

        var targets = monitors.ToDictionary(m => m.Id, m => (m.SiteName, m.Row.Target));

        return new StatusPageViewModel(
            tenantId,
            organisation,
            Rollup.Availability([.. cards.Select(c => c.Card)]),
            [.. cards.Select(c => new StatusSiteViewModel(c.Card.Name, c.Card.Status, c.Rows))],
            [.. incidents.Select(i => new StatusIncidentViewModel(
                targets[i.CheckId].SiteName,
                targets[i.CheckId].Target,
                i.StartedAt,
                i.ResolvedAt,
                i.ResolvedAt - i.StartedAt))],
            Elapsed.Describe(_window),
            seededBefore,
            now);
    }
}
