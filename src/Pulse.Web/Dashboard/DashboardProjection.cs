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
                    .OrderByDescending(r => r.CheckedAt)
                    .Take(_historySamples)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var incidents = await context.Incidents
            .Where(i => i.ResolvedAt == null || i.ResolvedAt >= since)
            .Select(i => new { i.CheckId, i.StartedAt, i.ResolvedAt, i.LastErrorKind })
            .ToListAsync(cancellationToken);

        var completed = await context.CheckResults
            .CountAsync(
                r => r.ObservedFrom == DemoData.LiveOrigin && r.CheckedAt >= heartbeat.StartedAt,
                cancellationToken);

        var lastSuccess = await context.CheckResults
            .Where(r => r.ObservedFrom == DemoData.LiveOrigin
                && (r.Status == CheckStatus.Up || r.Status == CheckStatus.Degraded))
            .MaxAsync(r => (DateTimeOffset?)r.CheckedAt, cancellationToken);

        var seededBefore = await context.CheckResults
            .Where(r => r.ObservedFrom == DemoData.SeedOrigin)
            .MaxAsync(r => (DateTimeOffset?)r.CheckedAt, cancellationToken);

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
            .OrderByDescending(o => o.Result.CheckedAt)
            .ToList();

        return new DashboardViewModel(
            tenantId,
            Rollup.Availability(cards),
            new MonitoringHealthViewModel(heartbeat.LastCycleAt, lastSuccess, completed, heartbeat.IsRunning),
            [.. cards.Where(c => c.Status is CheckStatus.Down or CheckStatus.Degraded or CheckStatus.Unknown)
                     .OrderByDescending(c => Rollup.Severity(c.Status))
                     .ThenBy(c => c.Name, StringComparer.Ordinal)],
            [.. cards.Where(c => c.Status is CheckStatus.Up or CheckStatus.Paused)
                     .OrderBy(c => c.Name, StringComparer.Ordinal)],
            [.. incidents
                .OrderByDescending(i => i.ResolvedAt ?? i.StartedAt)
                .Take(_incidentRows)
                .Select(i => new IncidentRowViewModel(
                    i.ResolvedAt ?? i.StartedAt,
                    checks.First(c => c.Id == i.CheckId).SiteName,
                    checks.First(c => c.Id == i.CheckId).Name,
                    i.ResolvedAt is DateTimeOffset resolved
                        ? $"Recovered after {Elapsed.Describe(resolved - i.StartedAt)}"
                        : $"Ongoing: {Wording.Outcome(CheckStatus.Down, null, null, i.LastErrorKind)}",
                    i.ResolvedAt is not null))],
            [.. Notable(observations, spans)
                .Select(o => new ObservationRowViewModel(
                    o.Result.CheckedAt,
                    o.SiteName,
                    o.CheckName,
                    Wording.Outcome(o.Result.Status, o.Result.ResponseMs, o.Result.StatusCode, o.Result.ErrorKind),
                    WhyNoIncident(o.Result, spans[o.Result.CheckId])))],
            seededBefore);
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

        return [.. window.OrderByDescending(o => o.Result.CheckedAt)];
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
            EnteredStateAt(now));

        private DateTimeOffset EnteredStateAt(DateTimeOffset now)
        {
            var entered = now;

            foreach (var result in Recent)
            {
                if (result.Status != Status)
                {
                    break;
                }

                entered = result.CheckedAt;
            }

            return entered;
        }
    }
}
