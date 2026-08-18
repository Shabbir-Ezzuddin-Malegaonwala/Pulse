using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class ObservationRecorder(ApplicationDbContext context) : IObservationRecorder
{
    public Task RecordAsync(
        Check check,
        DateTimeOffset scheduledFor,
        DateTimeOffset observedAt,
        ProbeOutcome outcome,
        CancellationToken cancellationToken)
    {
        var detail = outcome.ErrorDetail?[..Math.Min(outcome.ErrorDetail.Length, 512)];

        // Raw SQL for two reasons: re-running a slot must be a silent no-op, and this path is
        // cross-tenant so the stamping interceptor has no tenant of its own to apply.
        return context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "CheckResult"
                ("CheckId", "TenantId", "ScheduledFor", "CheckedAt", "Status",
                 "ResponseMs", "StatusCode", "ErrorKind", "ErrorDetail", "TlsExpiresAt", "ObservedFrom")
            VALUES
                ({check.Id}, {check.TenantId}, {scheduledFor}, {observedAt}, {(int)outcome.Status},
                 {outcome.ResponseMs}, {outcome.StatusCode}, {(int?)outcome.ErrorKind}, {detail}, {outcome.TlsExpiresAt}, 'local')
            ON CONFLICT DO NOTHING
            """,
            cancellationToken);
    }
}
