using System.Globalization;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Checking;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Probing;

namespace Pulse.Web.Management;

public sealed class CheckService(
    ApplicationDbContext context,
    ICheckTargetParser parser,
    IEndpointValidator validator,
    INextRunCalculator nextRun,
    IIncidentService incidents,
    TimeProvider timeProvider) : ICheckService
{
    private const int _observationRows = 50;

    // Large enough that a normal delete is one or two round trips, small enough that the
    // transaction behind each one stays ordinary.
    private const int _deleteBatch = 10_000;

    private static readonly (string Label, TimeSpan Span)[] _uptimeWindows =
    [
        ("24 hours", TimeSpan.FromHours(24)),
        ("7 days", TimeSpan.FromDays(7)),
        ("30 days", TimeSpan.FromDays(30)),
    ];

    public async Task<CheckFormViewModel?> ExistingAsync(Guid checkId, CancellationToken cancellationToken)
    {
        var check = await context.Checks
            .Include(c => c.Site)
            .FirstOrDefaultAsync(c => c.Id == checkId, cancellationToken);

        if (check is null)
        {
            return null;
        }

        return new CheckFormViewModel
        {
            Id = check.Id,
            SiteId = check.SiteId,
            SiteName = check.Site.Name,
            Target = Wording.CheckName(check.Kind, check.Host, check.Path, check.Port),
            Kind = check.Kind,
            Url = check.Kind is CheckKind.Http ? Address(check) : null,
            Host = check.Kind is CheckKind.Tcp ? check.Host : null,
            Port = check.Kind is CheckKind.Tcp ? check.Port : null,
            IntervalSeconds = check.IntervalSeconds,
            TimeoutMs = check.TimeoutMs,
            FailureThreshold = check.FailureThreshold,
            DegradedMs = check.DegradedMs,
            ExpectContent = check.ExpectContent,
            ForbidContent = check.ForbidContent,
            IsPublic = check.IsPublic,
        };
    }

    public async Task<CheckDetailViewModel?> DetailAsync(Guid checkId, CancellationToken cancellationToken)
    {
        var check = await context.Checks
            .Where(c => c.Id == checkId)
            .Select(c => new
            {
                c.Id,
                c.SiteId,
                SiteName = c.Site.Name,
                c.Kind,
                c.Host,
                c.Path,
                c.Port,
                c.IntervalSeconds,
                c.IsEnabled,
                c.CreatedAt,
                Schedule = context.CheckSchedules
                    .Where(s => s.CheckId == c.Id)
                    .Select(s => new { s.LatestStatus, s.LastRunAt, s.LastSuccessAt })
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (check is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();

        var observations = await context.CheckResults
            .Where(r => r.CheckId == checkId)
            // The slot, not the write. See the note in StatusPageProjection.
            .OrderByDescending(r => r.ScheduledFor)
            .Take(_observationRows)
            .Select(r => new ObservationDetailViewModel(r.CheckedAt, r.Status, r.ResponseMs, r.StatusCode, r.ErrorKind))
            .ToListAsync(cancellationToken);

        var outages = await context.Incidents
            .Where(i => i.CheckId == checkId)
            .OrderByDescending(i => i.StartedAt)
            .Select(i => new OutageRowViewModel(i.StartedAt, i.ResolvedAt, (i.ResolvedAt ?? now) - i.StartedAt))
            .ToListAsync(cancellationToken);

        var seededBefore = await context.CheckResults
            .Where(r => r.CheckId == checkId && r.ObservedFrom == DemoData.SeedOrigin)
            .MaxAsync(r => (DateTimeOffset?)r.CheckedAt, cancellationToken);

        var uptime = new List<UptimeRowViewModel>();

        foreach (var (label, span) in _uptimeWindows)
        {
            // A window reaching back past the check's creation is not 100% available, it is unmeasured.
            var from = now - span < check.CreatedAt ? check.CreatedAt : now - span;

            // Summed in the database. Ninety days of one check at the thirty-second floor is ~259,000
            // rows, and loading them to add up four figures is the same mistake the public page made,
            // behind a login instead of in front of one.
            var totals = await context.CheckResults
                .Where(r => r.CheckId == checkId && r.ScheduledFor >= from && r.ScheduledFor < now)
                .GroupBy(r => r.Status)
                .Select(g => new { Status = g.Key, Seconds = g.Sum(r => (long)r.IntervalSeconds) })
                .ToListAsync(cancellationToken);

            // The label is the span the row is headed with - "90 days" - and it is what decides whether
            // a figure may be printed. The measurable span is how much of it the check has existed
            // for. Passing the second as the first let the guard shrink to fit the data, so a check
            // six minutes old published "100%" under "90 days".
            var coverage = Uptime.FromTotals(
                totals.Select(t => (t.Status, TimeSpan.FromSeconds(t.Seconds))),
                label: span,
                measurable: now - from,
                everAnswered: check.Schedule?.LastSuccessAt is not null);

            uptime.Add(new UptimeRowViewModel(label, coverage.Percentage, coverage.Measured));
        }

        return new CheckDetailViewModel(
            check.Id,
            check.SiteId,
            check.SiteName,
            Wording.CheckName(check.Kind, check.Host, check.Path, check.Port),
            check.Kind,
            check.IntervalSeconds,
            check.Schedule is null ? CheckStatus.Pending : check.Schedule.LatestStatus,
            check.IsEnabled,
            check.Schedule?.LastRunAt,
            check.Schedule?.LastSuccessAt,
            uptime,
            outages,
            observations,
            seededBefore);
    }

    public async Task<SaveResult> CreateAsync(Guid siteId, CheckFormViewModel form, CancellationToken cancellationToken)
    {
        if (!await context.Sites.AnyAsync(s => s.Id == siteId, cancellationToken))
        {
            return SaveResult.Failed(string.Empty, "That entry no longer exists.");
        }

        var quota = await QuotaAsync(cancellationToken);

        if (quota is not null)
        {
            return quota;
        }

        var check = new Check
        {
            Id = Guid.NewGuid(),
            SiteId = siteId,
            Host = string.Empty,
            IsEnabled = true,
            CreatedAt = timeProvider.GetUtcNow(),
        };

        var applied = await ApplyAsync(check, form, cancellationToken);

        if (!applied.Succeeded)
        {
            return applied;
        }

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = check.CreatedAt.AddSeconds(StartOffsetSeconds(check.Id, check.IntervalSeconds)),
            LatestStatus = CheckStatus.Pending,
        });

        await context.SaveChangesAsync(cancellationToken);

        return SaveResult.Ok;
    }

    public async Task<SaveResult> UpdateAsync(Guid checkId, CheckFormViewModel form, CancellationToken cancellationToken)
    {
        var check = await context.Checks.FirstOrDefaultAsync(c => c.Id == checkId, cancellationToken);

        if (check is null)
        {
            return SaveResult.Failed(string.Empty, "That check no longer exists.");
        }

        var applied = await ApplyAsync(check, form, cancellationToken);

        if (!applied.Succeeded)
        {
            return applied;
        }

        await context.SaveChangesAsync(cancellationToken);

        return SaveResult.Ok;
    }

    public async Task<Guid?> SetEnabledAsync(Guid checkId, bool isEnabled, CancellationToken cancellationToken)
    {
        var check = await context.Checks.FirstOrDefaultAsync(c => c.Id == checkId, cancellationToken);

        if (check is null)
        {
            return null;
        }

        check.IsEnabled = isEnabled;

        if (!isEnabled)
        {
            // The runner returns early on a disabled check, so an incident open at this moment could
            // never be closed by anything: a permanent outage on the board for a target nobody is
            // watching. SPEC-04 C-07 and SPEC-05 E-12 both said this happened; neither was true.
            await incidents.CloseAsync(
                checkId,
                ResolutionReason.Disabled,
                timeProvider.GetUtcNow(),
                cancellationToken);
        }

        if (isEnabled)
        {
            var schedule = await context.CheckSchedules.FirstAsync(s => s.CheckId == checkId, cancellationToken);

            // Back onto the grid, not to this instant. Resuming to "now" put the check permanently
            // off its sampling lattice, and made pause-resume a way for a signed-in user to make the
            // server open as many connections to a chosen host as they cared to ask for.
            schedule.NextRunAt = nextRun.NextRun(schedule, check);

            // And confirmation starts again. Failures counted before the pause say nothing about the
            // present: we stopped looking, so whatever happened while we were not looking is not
            // evidence. Carrying the old count over would confirm an outage on the first failure
            // after a resume, on the strength of observations from another era.
            schedule.ConsecutiveFailures = 0;
        }

        await context.SaveChangesAsync(cancellationToken);

        return check.SiteId;
    }

    public async Task<Guid?> DeleteAsync(Guid checkId, CancellationToken cancellationToken)
    {
        var check = await context.Checks.FirstOrDefaultAsync(c => c.Id == checkId, cancellationToken);

        if (check is null)
        {
            return null;
        }

        // History is removed in bounded batches before the check itself. The foreign key cascades, so
        // removing the check alone deleted every observation in ONE transaction: 129,600 rows for a
        // single check at ninety days, and a thousand-check account is a hundred million. That is a
        // lock held across the whole burst and a write-ahead log spike to match, inside a request
        // somebody is waiting on. Batching does not make the wait short - moving the reap to a
        // background pass is what does that, and it is deferred - but it stops one delete from being
        // one enormous transaction.
        int removed;

        do
        {
            removed = await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                DELETE FROM "CheckResult"
                WHERE ctid IN (
                    SELECT ctid FROM "CheckResult" WHERE "CheckId" = {checkId} LIMIT {_deleteBatch}
                )
                """,
                cancellationToken);
        }
        while (removed == _deleteBatch);

        context.Checks.Remove(check);
        await context.SaveChangesAsync(cancellationToken);

        return check.SiteId;
    }

    // Spreading start times keeps a batch created in the same second from firing in the same second.
    private static int StartOffsetSeconds(Guid checkId, int intervalSeconds) =>
        (int)(BitConverter.ToUInt32(checkId.ToByteArray()) % (uint)intervalSeconds);

    private static string Address(Check check) =>
        new UriBuilder(
            check.Scheme == CheckScheme.Https ? Uri.UriSchemeHttps : Uri.UriSchemeHttp,
            check.Host,
            check.Port ?? -1,
            check.Path ?? "/").Uri.ToString();

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<SaveResult> ApplyAsync(Check check, CheckFormViewModel form, CancellationToken cancellationToken)
    {
        var errors = CheckRules.Validate(form);

        if (errors.Count > 0)
        {
            return new SaveResult(errors);
        }

        var addressField = form.Kind is CheckKind.Http
            ? nameof(CheckFormViewModel.Url)
            : nameof(CheckFormViewModel.Host);

        var host = form.Host?.Trim() ?? string.Empty;
        var target = default(CheckTarget);

        if (form.Kind is CheckKind.Http)
        {
            var parsed = parser.Parse(form.Url ?? string.Empty);

            if (parsed.Target is null)
            {
                return SaveResult.Failed(addressField, parsed.Error!);
            }

            target = parsed.Target;
            host = target.Host;
        }

        if (host.Length > 255)
        {
            return SaveResult.Failed(addressField, "That host name is too long to monitor.");
        }

        // User experience only: the guarantee is at execution time, where the probe validates the
        // endpoint again before it connects. Never drop that check on the strength of this one.
        var refusal = await RefuseInternalAsync(host, addressField, cancellationToken);

        if (refusal is not null)
        {
            return refusal;
        }

        var plan = await PlanAsync(cancellationToken);
        var floor = Plans.MinimumIntervalSeconds(plan);

        if (form.IntervalSeconds < floor)
        {
            return SaveResult.Failed(
                nameof(form.IntervalSeconds),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {plan} plan checks at most once every {floor} seconds. Move to a larger plan to check more often."));
        }

        check.Kind = form.Kind;
        check.Host = host;
        check.Scheme = target?.Scheme;
        check.Path = target?.Path;
        check.Port = target is null ? form.Port : target.Port;
        check.IntervalSeconds = form.IntervalSeconds;
        check.TimeoutMs = form.TimeoutMs;
        check.FailureThreshold = form.FailureThreshold;
        check.DegradedMs = form.DegradedMs;
        check.ExpectContent = Trimmed(form.ExpectContent);
        check.ForbidContent = Trimmed(form.ForbidContent);
        check.IsPublic = form.IsPublic;

        return SaveResult.Ok;
    }

    private async Task<SaveResult?> RefuseInternalAsync(string host, string field, CancellationToken cancellationToken)
    {
        try
        {
            return (await validator.ValidateAsync(host, cancellationToken)).IsAllowed
                ? null
                : SaveResult.Failed(field, "That address points inside a private network, so Pulse will not monitor it.");
        }
        catch (SocketException)
        {
            return SaveResult.Failed(field, "That host name could not be resolved.");
        }
    }

    public async Task<PlanTier> PlanAsync(CancellationToken cancellationToken) =>
        await context.Tenants
            .Where(t => t.Id == context.CurrentTenantId)
            .Select(t => t.Plan)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<int> CountAsync(CancellationToken cancellationToken) =>
        await context.Checks.CountAsync(cancellationToken);

    private async Task<SaveResult?> QuotaAsync(CancellationToken cancellationToken)
    {
        var plan = await PlanAsync(cancellationToken);
        var limit = Plans.CheckLimit(plan);

        return await context.Checks.CountAsync(cancellationToken) < limit
            ? null
            : SaveResult.Failed(
                string.Empty,
                string.Create(
                    CultureInfo.InvariantCulture,
                    // Names a way out that exists. "Move to a larger plan" pointed at something that
                    // cannot be bought, and the pricing page then pointed at a contact address that is
                    // not configured - three pages of redirection ending nowhere.
                    $"The {plan} plan allows {limit} checks, and this account is using all of them. Remove one first, or write to us and we will raise the limit by hand."));
    }
}
