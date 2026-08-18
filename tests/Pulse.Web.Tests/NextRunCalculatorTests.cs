using Pulse.Web.Checking;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

public sealed class NextRunCalculatorTests
{
    private static readonly DateTimeOffset _slot = new(2026, 8, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly Check _check = new() { Host = "example.test", IntervalSeconds = 60 };

    [Fact]
    public void ALateRunStaysOnTheOriginalGrid()
    {
        var now = _slot + TimeSpan.FromSeconds(3);
        var calculator = new NextRunCalculator(new FixedTimeProvider(now));

        var next = calculator.NextRun(new CheckSchedule { NextRunAt = _slot }, _check);

        Assert.Equal(_slot.AddSeconds(60), next);
        Assert.NotEqual(now.AddSeconds(60), next);
    }

    [Fact]
    public void AScheduleManyIntervalsBehindAdvancesToTheNextFutureSlot()
    {
        var now = _slot + TimeSpan.FromMinutes(10);
        var calculator = new NextRunCalculator(new FixedTimeProvider(now));

        var next = calculator.NextRun(new CheckSchedule { NextRunAt = _slot }, _check);

        Assert.Equal(_slot.AddSeconds(11 * 60), next);
        Assert.True(next > now);
        Assert.Equal(0, (next - _slot).TotalSeconds % _check.IntervalSeconds);
    }

    [Fact]
    public void ASlotFallingExactlyOnNowStillAdvancesIntoTheFuture()
    {
        var calculator = new NextRunCalculator(new FixedTimeProvider(_slot.AddSeconds(60)));

        Assert.Equal(_slot.AddSeconds(120), calculator.NextRun(new CheckSchedule { NextRunAt = _slot }, _check));
    }
}
