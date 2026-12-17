using Microsoft.EntityFrameworkCore;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Management;

namespace Pulse.Web.Administration;

// The one service in the product that reads across every account. It is confined to this class on
// purpose: every IgnoreQueryFilters() call the administrator needs lives here, so the rest of the
// codebase keeps its single rule and this file is the only place a reviewer has to read to know what
// an administrator can reach.
public sealed class PlatformService(
    ApplicationDbContext context,
    MonitoringHeartbeat heartbeat,
    TimeProvider timeProvider) : IPlatformService
{
    private const int _busiestAccounts = 8;
    private const int _recentActions = 8;

    public async Task<PlatformOverviewViewModel> OverviewAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var accounts = await AccountsAsync(search: null, cancellationToken);

        // Cross-tenant by design: this is the platform's own view of itself.
        var results = await context.CheckResults.IgnoreQueryFilters().LongCountAsync(cancellationToken);
        var overdue = await context.CheckSchedules
            .IgnoreQueryFilters()
            .CountAsync(s => s.NextRunAt <= now.AddMinutes(-1), cancellationToken);

        return new PlatformOverviewViewModel(
            accounts.Count,
            accounts.Count(a => !a.IsActive),
            accounts.Sum(a => a.Checks),
            accounts.Sum(a => a.OpenIncidents),
            results,
            heartbeat.LastCycleAt,
            heartbeat.IsRunning,
            overdue,
            [.. accounts.OrderByDescending(a => a.Checks).ThenBy(a => a.Name, StringComparer.Ordinal).Take(_busiestAccounts)],
            await ActivityAsync(_recentActions, cancellationToken));
    }

    public async Task<IReadOnlyList<AccountRowViewModel>> AccountsAsync(string? search, CancellationToken cancellationToken)
    {
        var term = search?.Trim();

        // Cross-tenant by design: the administrator's list of every account on the platform.
        var tenants = await context.Tenants
            .IgnoreQueryFilters()
            .Where(t => term == null || term == string.Empty || EF.Functions.ILike(t.Name, "%" + term + "%"))
            .Select(t => new { t.Id, t.Name, t.Plan, t.IsActive, t.CreatedAt })
            .ToListAsync(cancellationToken);

        var ids = tenants.ConvertAll(t => t.Id);

        // Cross-tenant by design: counted per account for the list above.
        var checks = await context.Checks
            .IgnoreQueryFilters()
            .Where(c => ids.Contains(c.TenantId))
            .GroupBy(c => c.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.TenantId, g => g.Count, cancellationToken);

        // Cross-tenant by design: open incidents per account.
        var incidents = await context.Incidents
            .IgnoreQueryFilters()
            .Where(i => ids.Contains(i.TenantId) && i.ResolvedAt == null)
            .GroupBy(i => i.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.TenantId, g => g.Count, cancellationToken);

        // Cross-tenant by design: when each account last produced a result, which is how an
        // administrator spots an account whose monitoring has quietly stopped.
        var lastResults = await context.CheckResults
            .IgnoreQueryFilters()
            .Where(r => ids.Contains(r.TenantId))
            .GroupBy(r => r.TenantId)
            .Select(g => new { TenantId = g.Key, At = g.Max(r => r.ScheduledFor) })
            .ToDictionaryAsync(g => g.TenantId, g => g.At, cancellationToken);

        return
        [
            .. tenants
                .Select(t => new AccountRowViewModel(
                    t.Id,
                    t.Name,
                    t.Plan,
                    t.IsActive,
                    checks.GetValueOrDefault(t.Id),
                    Plans.CheckLimit(t.Plan),
                    incidents.GetValueOrDefault(t.Id),
                    t.CreatedAt,
                    lastResults.TryGetValue(t.Id, out var at) ? at : null))
                .OrderBy(a => a.Name, StringComparer.Ordinal),
        ];
    }

    public async Task<AccountDetailViewModel?> AccountAsync(Guid tenantId, string administrator, CancellationToken cancellationToken)
    {
        var accounts = await AccountsAsync(search: null, cancellationToken);
        var account = accounts.FirstOrDefault(a => a.TenantId == tenantId);

        if (account is null)
        {
            return null;
        }

        // Cross-tenant by design: who can sign in to this account.
        var users = await context.Users
            .IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId)
            .Select(u => new AccountUserViewModel(u.Email ?? string.Empty, u.EmailConfirmed, u.LockoutEnd))
            .ToListAsync(cancellationToken);

        // Cross-tenant by design: every check this account is running, with its current state.
        var checks = await context.Checks
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .Select(c => new
            {
                c.Id,
                SiteName = c.Site.Name,
                c.Kind,
                c.Host,
                c.Path,
                c.Port,
                c.IsEnabled,
                c.IsPublic,
                c.IntervalSeconds,
                // Cross-tenant, like everything in this class.
                Schedule = context.CheckSchedules
                    .IgnoreQueryFilters()
                    .Where(s => s.CheckId == c.Id)
                    .Select(s => new { s.LatestStatus, s.LastRunAt })
                    .FirstOrDefault(),
                // Cross-tenant, like everything in this class.
                Latest = context.CheckResults
                    .IgnoreQueryFilters()
                    .Where(r => r.CheckId == c.Id)
                    .OrderByDescending(r => r.ScheduledFor)
                    .Select(r => new { r.Status, r.ResponseMs, r.StatusCode, r.ErrorKind })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        // Cross-tenant by design: the account's incidents, open and closed.
        var incidents = await context.Incidents
            .IgnoreQueryFilters()
            .Where(i => i.TenantId == tenantId)
            .OrderByDescending(i => i.StartedAt)
            .Take(50)
            .Select(i => new
            {
                i.CheckId,
                i.StartedAt,
                i.ResolvedAt,
                i.ResolutionReason,
                i.LastErrorKind,
            })
            .ToListAsync(cancellationToken);

        var names = checks.ToDictionary(
            c => c.Id,
            c => Wording.CheckName(c.Kind, c.Host, c.Path, c.Port));

        var sites = checks
            .GroupBy(c => c.SiteName)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new AccountSiteViewModel(
                g.Key,
                [
                    .. g.Select(c => new AccountCheckViewModel(
                        c.Id,
                        names[c.Id],
                        c.Schedule?.LatestStatus ?? CheckStatus.Pending,
                        c.IsEnabled,
                        c.IsPublic,
                        c.IntervalSeconds,
                        c.Schedule?.LastRunAt,
                        c.Latest is null
                            ? "No results yet"
                            : Wording.Outcome(c.Latest.Status, c.Latest.ResponseMs, c.Latest.StatusCode, c.Latest.ErrorKind)))
                        .OrderBy(c => c.Target, StringComparer.Ordinal),
                ]))
            .ToList();

        await RecordAsync(
            administrator,
            AdminActionKind.ViewedAccount,
            tenantId,
            account.Name,
            detail: string.Empty,
            cancellationToken);

        return new AccountDetailViewModel(
            account,
            users,
            sites,
            [
                .. incidents.Select(i => new AccountIncidentViewModel(
                    names.GetValueOrDefault(i.CheckId, "a deleted check"),
                    i.StartedAt,
                    i.ResolvedAt,
                    i.ResolutionReason,
                    i.LastErrorKind)),
            ]);
    }

    public async Task<bool> ChangePlanAsync(
        Guid tenantId,
        PlanTier plan,
        string reason,
        string administrator,
        CancellationToken cancellationToken)
    {
        // Cross-tenant by design: raising a customer's limits is the reason this portal exists.
        var tenant = await context.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return false;
        }

        var was = tenant.Plan;
        tenant.Plan = plan;

        await RecordAsync(
            administrator,
            AdminActionKind.ChangedPlan,
            tenantId,
            tenant.Name,
            $"{was} to {plan}. {reason}".Trim(),
            cancellationToken);

        return true;
    }

    public async Task<bool> SetActiveAsync(
        Guid tenantId,
        bool isActive,
        string reason,
        string administrator,
        CancellationToken cancellationToken)
    {
        // Cross-tenant by design: suspending an account is stated in the terms and needs a mechanism.
        var tenant = await context.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return false;
        }

        tenant.IsActive = isActive;

        await RecordAsync(
            administrator,
            isActive ? AdminActionKind.Restored : AdminActionKind.Suspended,
            tenantId,
            tenant.Name,
            reason,
            cancellationToken);

        return true;
    }

    public async Task<IReadOnlyList<AdminActionRowViewModel>> ActivityAsync(int take, CancellationToken cancellationToken) =>
        await context.AdminActions
            .OrderByDescending(a => a.At)
            .Take(take)
            .Select(a => new AdminActionRowViewModel(a.AdministratorEmail, a.Kind, a.TenantName, a.Detail, a.At))
            .ToListAsync(cancellationToken);

    private async Task RecordAsync(
        string administrator,
        AdminActionKind kind,
        Guid tenantId,
        string tenantName,
        string detail,
        CancellationToken cancellationToken)
    {
        context.AdminActions.Add(new AdminAction
        {
            Id = Guid.NewGuid(),
            AdministratorEmail = administrator,
            Kind = kind,
            TenantId = tenantId,
            TenantName = tenantName,
            Detail = detail,
            At = timeProvider.GetUtcNow(),
        });

        await context.SaveChangesAsync(cancellationToken);
    }
}
