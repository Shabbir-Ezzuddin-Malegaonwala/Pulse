using System.Globalization;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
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
    TimeProvider timeProvider) : ICheckService
{
    private const int _observationRows = 50;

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
            RetryDelaySeconds = check.RetryDelaySeconds,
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
        var slot = TimeSpan.FromSeconds(check.IntervalSeconds);
        var earliest = now - _uptimeWindows[^1].Span - slot;

        var measured = await context.CheckResults
            .Where(r => r.CheckId == checkId && r.CheckedAt >= earliest)
            .Select(r => new { r.CheckedAt, r.Status })
            .ToListAsync(cancellationToken);

        var observations = await context.CheckResults
            .Where(r => r.CheckId == checkId)
            .OrderByDescending(r => r.CheckedAt)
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

        var samples = measured.Select(r => (r.CheckedAt, r.Status)).ToList();
        var uptime = new List<UptimeRowViewModel>();

        foreach (var (label, span) in _uptimeWindows)
        {
            // A window reaching back past the check's creation is not 100% available, it is unmeasured.
            var from = now - span < check.CreatedAt ? check.CreatedAt : now - span;
            var coverage = Uptime.Over(samples, from, now, slot);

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

        if (isEnabled)
        {
            var schedule = await context.CheckSchedules.FirstAsync(s => s.CheckId == checkId, cancellationToken);
            schedule.NextRunAt = timeProvider.GetUtcNow();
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

        check.Kind = form.Kind;
        check.Host = host;
        check.Scheme = target?.Scheme;
        check.Path = target?.Path;
        check.Port = target is null ? form.Port : target.Port;
        check.IntervalSeconds = form.IntervalSeconds;
        check.TimeoutMs = form.TimeoutMs;
        check.RetryDelaySeconds = form.RetryDelaySeconds;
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

    private async Task<SaveResult?> QuotaAsync(CancellationToken cancellationToken)
    {
        var plan = await context.Tenants
            .Where(t => t.Id == context.CurrentTenantId)
            .Select(t => t.Plan)
            .FirstOrDefaultAsync(cancellationToken);

        var limit = Plans.CheckLimit(plan);

        return await context.Checks.CountAsync(cancellationToken) < limit
            ? null
            : SaveResult.Failed(
                string.Empty,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {plan} plan allows {limit} checks. Remove one or move to a larger plan to add another."));
    }
}
