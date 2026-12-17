using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class ObservationRecorder(ApplicationDbContext context) : IObservationRecorder
{
    public async Task<bool> RecordAsync(
        Check check,
        DateTimeOffset scheduledFor,
        DateTimeOffset observedAt,
        ProbeOutcome outcome,
        CancellationToken cancellationToken)
    {
        var detail = outcome.ErrorDetail?[..Math.Min(outcome.ErrorDetail.Length, 512)];

        // Raw SQL for two reasons: re-running a slot must be a silent no-op, and this path is
        // cross-tenant so the stamping interceptor has no tenant of its own to apply.
        var written = await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "CheckResult"
                ("CheckId", "TenantId", "ScheduledFor", "CheckedAt", "Status",
                 "IntervalSeconds", "ResponseMs", "StatusCode", "ErrorKind", "ErrorDetail", "TlsExpiresAt", "ObservedFrom")
            VALUES
                ({check.Id}, {check.TenantId}, {scheduledFor}, {observedAt}, {(int)outcome.Status}, {check.IntervalSeconds},
                 {outcome.ResponseMs}, {outcome.StatusCode}, {(int?)outcome.ErrorKind}, {detail}, {outcome.TlsExpiresAt}, 'local')
            ON CONFLICT DO NOTHING
            """,
            cancellationToken);

        return written == 1;
    }
}
