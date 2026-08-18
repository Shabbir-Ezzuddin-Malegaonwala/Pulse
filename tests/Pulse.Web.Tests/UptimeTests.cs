using Pulse.Web.Dashboard;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

public sealed class UptimeTests
{
    private static readonly DateTimeOffset _start = new(2026, 8, 18, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _slot = TimeSpan.FromMinutes(1);

    [Fact]
    public void AStretchNobodyMeasuredLeavesTheDenominatorInsteadOfCountingAsDowntime()
    {
        // Forty one-minute observations inside a one-hour window, four of them failures. The last
        // twenty minutes were never observed: treating them as downtime would report 60%.
        var observations = Enumerable
            .Range(0, 40)
            .Select(minute => (_start.AddMinutes(minute), minute is >= 10 and < 14 ? CheckStatus.Down : CheckStatus.Up))
            .ToList();

        var coverage = Uptime.Over(observations, _start, _start.AddHours(1), _slot);

        Assert.Equal(TimeSpan.FromMinutes(40), coverage.Measured);
        Assert.Equal(TimeSpan.FromMinutes(4), coverage.Downtime);
        Assert.Equal(90d, coverage.Percentage);
    }

    [Fact]
    public void AWindowEntirelyBeforeTheCheckExistedReportsNoDataRatherThanFullAvailability()
    {
        var observations = Enumerable
            .Range(0, 60)
            .Select(minute => (_start.AddMinutes(minute), CheckStatus.Up))
            .ToList();

        var coverage = Uptime.Over(observations, _start.AddDays(-30), _start.AddDays(-29), _slot);

        Assert.Equal(TimeSpan.Zero, coverage.Measured);
        Assert.Null(coverage.Percentage);
    }

    [Fact]
    public void ObservationsAreClippedToTheWindowAndNeverCountTwice()
    {
        var observations = new[]
        {
            (_start.AddSeconds(-30), CheckStatus.Up),
            (_start.AddSeconds(30), CheckStatus.Down),
        };

        var coverage = Uptime.Over(observations, _start, _start.AddMinutes(1), _slot);

        Assert.Equal(TimeSpan.FromMinutes(1), coverage.Measured);
        Assert.Equal(TimeSpan.FromSeconds(30), coverage.Downtime);
        Assert.Equal(50d, coverage.Percentage);
    }
}
