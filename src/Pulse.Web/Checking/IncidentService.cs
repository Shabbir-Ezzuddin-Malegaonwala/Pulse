using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class IncidentService(ApplicationDbContext context) : IIncidentService
{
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
        // The outage began at the first failed observation, and the failures since are one interval apart.
        var startedAt = observedAt - TimeSpan.FromSeconds((transition.ConsecutiveFailures - 1) * check.IntervalSeconds);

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
