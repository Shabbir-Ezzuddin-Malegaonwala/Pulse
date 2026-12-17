using Pulse.Web.Dashboard;

namespace Pulse.Web.Checking;

public sealed partial class CheckSchedulerService(
    IServiceScopeFactory scopeFactory,
    MonitoringHeartbeat heartbeat,
    ILogger<CheckSchedulerService> logger) : BackgroundService
{
    // One slow target must not delay anybody else's check. Running the batch one at a time meant a
    // single account could stall every tenant on the platform simply by pointing a check at a host
    // that accepts the connection and then answers slowly - which needs no privilege at all.
    private const int _concurrentProbes = 16;

    // A second, independent bound on how long one check may occupy a worker. The probe already
    // applies its own timeout; this exists for the case where it does not honour it. A guarantee
    // that depends on the thing it is guarding is not a guarantee.
    private static readonly TimeSpan _watchdog = TimeSpan.FromSeconds(90);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            IReadOnlyList<Domain.CheckSchedule> batch;

            using (var scope = scopeFactory.CreateScope())
            {
                batch = await scope.ServiceProvider
                    .GetRequiredService<IDueCheckProvider>()
                    .GetDueAsync(stoppingToken);
            }

            // Each check gets its own scope, and therefore its own DbContext: the context is not
            // thread-safe, so sharing one across the batch would corrupt state rather than speed it up.
            await Parallel.ForEachAsync(
                batch,
                new ParallelOptions { MaxDegreeOfParallelism = _concurrentProbes, CancellationToken = stoppingToken },
                async (schedule, token) => await RunOneAsync(schedule, token));

            heartbeat.CycleCompleted();
        }
    }

    private async Task RunOneAsync(Domain.CheckSchedule schedule, CancellationToken stoppingToken)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        attempt.CancelAfter(_watchdog);

        try
        {
            using var scope = scopeFactory.CreateScope();
            var runner = scope.ServiceProvider.GetRequiredService<ICheckRunner>();
            var due = scope.ServiceProvider.GetRequiredService<IDueCheckProvider>();
            var nextRun = scope.ServiceProvider.GetRequiredService<INextRunCalculator>();

            // Claimed before the probe, never after. Rescheduling afterwards means the row still
            // looks due for the whole time the probe is running, so the next tick a second later
            // picks the same check up again - and a check that takes ninety seconds is launched
            // ninety times at the customer's target. It also survives the probe throwing: the
            // schedule has already moved on, so a failing check retries at its interval instead of
            // every second forever.
            if (!await due.ClaimAsync(schedule, nextRun.NextRun(schedule, schedule.Check), stoppingToken))
            {
                return;
            }

            await runner.RunAsync(schedule.CheckId, schedule.NextRunAt, attempt.Token);
        }
        // The watchdog firing is this check overrunning, not the application stopping. No
        // observation is recorded, deliberately: when a probe hangs we do not know what the target
        // was doing, and guessing "down" is the mistake this product exists to avoid. The interval
        // is unmeasured, which is what the availability arithmetic already handles.
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            LogCheckOverran(logger, schedule.CheckId);
        }
        // One failing check must not kill the loop or skip the rest of the batch.
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCheckFailed(logger, ex, schedule.CheckId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Check {CheckId} failed to run.")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception, Guid checkId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Check {CheckId} exceeded the scheduler watchdog and was abandoned.")]
    private static partial void LogCheckOverran(ILogger logger, Guid checkId);
}
