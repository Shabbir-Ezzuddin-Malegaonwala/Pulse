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
    INotificationService notifications,
    TimeProvider timeProvider) : ICheckRunner
{
    public async Task RunAsync(Guid checkId, DateTimeOffset scheduledFor, CancellationToken cancellationToken)
    {
        // Running a check is deliberately cross-tenant: the caller is the scheduler, not a signed-in user.
        var schedule = await context.CheckSchedules
            .IgnoreQueryFilters()
            .Include(s => s.Check)
            .FirstOrDefaultAsync(s => s.CheckId == checkId, cancellationToken);

        if (schedule is null || !schedule.Check.IsEnabled)
        {
            return;
        }

        var check = schedule.Check;
        var outcome = await probes.First(p => p.CanProbe(check.Kind)).ProbeAsync(check, cancellationToken);
        var observedAt = timeProvider.GetUtcNow();

        await recorder.RecordAsync(check, scheduledFor, observedAt, outcome, cancellationToken);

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
    }
}
