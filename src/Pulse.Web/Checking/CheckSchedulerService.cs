using Pulse.Web.Dashboard;

namespace Pulse.Web.Checking;

public sealed partial class CheckSchedulerService(
    IServiceScopeFactory scopeFactory,
    MonitoringHeartbeat heartbeat,
    ILogger<CheckSchedulerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            using var scope = scopeFactory.CreateScope();
            var due = scope.ServiceProvider.GetRequiredService<IDueCheckProvider>();
            var runner = scope.ServiceProvider.GetRequiredService<ICheckRunner>();
            var nextRun = scope.ServiceProvider.GetRequiredService<INextRunCalculator>();

            foreach (var schedule in await due.GetDueAsync(stoppingToken))
            {
                try
                {
                    await runner.RunAsync(schedule.CheckId, schedule.NextRunAt, stoppingToken);
                    await due.RescheduleAsync(schedule, nextRun.NextRun(schedule, schedule.Check), stoppingToken);
                }
                // One failing check must not kill the loop or skip the rest of the batch.
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogCheckFailed(logger, ex, schedule.CheckId);
                }
            }

            heartbeat.CycleCompleted();
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Check {CheckId} failed to run.")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception, Guid checkId);
}
