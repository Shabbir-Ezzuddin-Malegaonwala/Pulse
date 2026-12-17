using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed class CheckRunner(
    ApplicationDbContext context,
    IEnumerable<ICheckProbe> probes,
    ICheckStateMachine stateMachine,
    IObservationRecorder recorder,
    IIncidentService incidents,
    INextRunCalculator nextRun,
    INotificationService notifications,
    TimeProvider timeProvider) : ICheckRunner
{
    public async Task<bool> RunNowAsync(Guid checkId, CancellationToken cancellationToken)
    {
        var schedule = await LoadAsync(checkId, cancellationToken);

        if (schedule is null)
        {
            return false;
        }

        return await RunAsync(checkId, nextRun.CurrentSlot(schedule, schedule.Check), cancellationToken);
    }

    public async Task<bool> RunAsync(Guid checkId, DateTimeOffset scheduledFor, CancellationToken cancellationToken)
    {
        var schedule = await LoadAsync(checkId, cancellationToken);

        if (schedule is null)
        {
            return false;
        }

        // Asked and answered. Checked before probing rather than only at the insert, because the
        // wasteful half of a repeated request is the outbound connection, not the row we discard.
        // Cross-tenant for the same reason the schedule read above is: the caller is the scheduler,
        // which belongs to no tenant. Confined by CheckId, which was already resolved for its tenant.
        var answered = await context.CheckResults
            .IgnoreQueryFilters()
            .AnyAsync(r => r.CheckId == checkId && r.ScheduledFor == scheduledFor, cancellationToken);

        if (answered)
        {
            return false;
        }

        var check = schedule.Check;
        var outcome = await probes.First(p => p.CanProbe(check.Kind)).ProbeAsync(check, cancellationToken);
        var observedAt = timeProvider.GetUtcNow();

        // Two callers can reach the same slot at once - the scheduler and a person pressing the
        // button. The insert decides which of them owns it, and the loser stops here rather than
        // moving the status or opening an incident on an observation nobody kept.
        if (!await recorder.RecordAsync(check, scheduledFor, observedAt, outcome, cancellationToken))
        {
            return false;
        }

        var transition = stateMachine.NextTransition(schedule, outcome, check);

        schedule.LatestStatus = transition.To;
        schedule.ConsecutiveFailures = transition.ConsecutiveFailures;
        schedule.LastRunAt = observedAt;

        if (outcome.Status is not CheckStatus.Down)
        {
            schedule.LastSuccessAt = observedAt;
        }

        await context.SaveChangesAsync(cancellationToken);

        var change = await incidents.ApplyAsync(check, transition, outcome.ErrorKind, observedAt, cancellationToken);

        if (change is not null)
        {
            await notifications.NotifyAsync(change, cancellationToken);
        }

        return true;
    }

    private async Task<CheckSchedule?> LoadAsync(Guid checkId, CancellationToken cancellationToken)
    {
        // Running a check is deliberately cross-tenant: the caller is the scheduler, not a signed-in user.
        var schedule = await context.CheckSchedules
            .IgnoreQueryFilters()
            .Include(s => s.Check)
            .FirstOrDefaultAsync(s => s.CheckId == checkId, cancellationToken);

        return schedule is null || !schedule.Check.IsEnabled ? null : schedule;
    }
}
