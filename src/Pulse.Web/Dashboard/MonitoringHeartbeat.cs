namespace Pulse.Web.Dashboard;

public sealed class MonitoringHeartbeat(TimeProvider timeProvider)
{
    private long _lastCycleTicks;

    public DateTimeOffset StartedAt { get; } = timeProvider.GetUtcNow();

    public DateTimeOffset? LastCycleAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastCycleTicks);

            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public bool IsRunning =>
        LastCycleAt is DateTimeOffset last && timeProvider.GetUtcNow() - last < TimeSpan.FromSeconds(10);

    public void CycleCompleted() => Interlocked.Exchange(ref _lastCycleTicks, timeProvider.GetUtcNow().UtcTicks);
}
