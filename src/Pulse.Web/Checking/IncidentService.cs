using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class IncidentService(ApplicationDbContext context) : IIncidentService
{
    public async Task CloseAsync(
        Guid checkId,
        ResolutionReason reason,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        // Cross-tenant like the rest of this service: closing an incident runs from the scheduler as
        // well as from a signed-in user, and the search is confined by a CheckId the caller has
        // already resolved for its own tenant.
        var open = await context.Incidents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.CheckId == checkId && i.ResolvedAt == null, cancellationToken);

        if (open is null)
        {
            return;
        }

        open.ResolvedAt = at;
        open.ResolutionReason = reason;

        // Deliberately no notification. The person who turned the check off does not need an email
        // saying the target recovered, because it did not - we stopped asking.
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IncidentChange?> ApplyAsync(
        Check check,
        CheckTransition transition,
        ErrorKind? errorKind,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        if (!transition.CrossedFailureThreshold && !transition.Recovered)
        {
            return null;
        }

        // Opening and closing incidents runs from the scheduler, which belongs to no tenant. The
        // search is confined by CheckId, and the check was already resolved for this tenant.
        var open = await context.Incidents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.CheckId == check.Id && i.ResolvedAt == null, cancellationToken);

        if (transition.Recovered)
        {
            if (open is null)
            {
                return null;
            }

            open.ResolvedAt = observedAt;
            open.ResolutionReason = ResolutionReason.Recovered;
            await context.SaveChangesAsync(cancellationToken);

            return new IncidentChange(open.Id, IncidentChangeKind.Resolved);
        }

        if (open is not null)
        {
            open.LastErrorKind = errorKind;
            await context.SaveChangesAsync(cancellationToken);

            return null;
        }

        var incidentId = Guid.NewGuid();

        // Read from the observations rather than derived from the check's CURRENT interval. Deriving
        // it assumed every failure in the streak was one present-day interval apart, so widening an
        // interval from a minute to an hour between two failures dated the outage two hours early and
        // the board announced "for 2 hours" about a two-minute outage. The rows know when they were.
        //
        // Cross-tenant like the rest of this service: the caller resolved the check for its tenant.
        var startedAt = await context.CheckResults
            .IgnoreQueryFilters()
            .Where(r => r.CheckId == check.Id)
            .OrderByDescending(r => r.ScheduledFor)
            .Take(transition.ConsecutiveFailures)
            .MinAsync(r => (DateTimeOffset?)r.ScheduledFor, cancellationToken)
            ?? observedAt;

        // Raw SQL: this path is cross-tenant, so the stamping interceptor has no tenant to apply on insert.
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "Incident" ("Id", "TenantId", "CheckId", "StartedAt", "ConfirmedAt", "LastErrorKind")
            VALUES ({incidentId}, {check.TenantId}, {check.Id}, {startedAt}, {observedAt}, {(int?)errorKind})
            """,
            cancellationToken);

        return new IncidentChange(incidentId, IncidentChangeKind.Opened);
    }
}
