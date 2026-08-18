using Pulse.Web.Checking;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

public sealed class CheckStateMachineTests
{
    private static readonly ProbeOutcome _down = new(CheckStatus.Down, null, null, ErrorKind.Timeout, null, null);
    private static readonly ProbeOutcome _up = new(CheckStatus.Up, 12, 200, null, null, null);

    private readonly CheckStateMachine _machine = new();
    private readonly Check _check = new() { Host = "example.test", IntervalSeconds = 60, FailureThreshold = 3 };

    [Fact]
    public void AFailureIncrementsTheConsecutiveCount()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Up, ConsecutiveFailures = 1 };

        Assert.Equal(2, _machine.NextTransition(schedule, _down, _check).ConsecutiveFailures);
    }

    [Fact]
    public void ASuccessResetsTheConsecutiveCount()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Down, ConsecutiveFailures = 7 };

        Assert.Equal(0, _machine.NextTransition(schedule, _up, _check).ConsecutiveFailures);
    }

    [Fact]
    public void TheThresholdIsCrossedOnTheObservationThatReachesIt()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Up, ConsecutiveFailures = 2 };

        Assert.True(_machine.NextTransition(schedule, _down, _check).CrossedFailureThreshold);
    }

    [Fact]
    public void TheThresholdIsNotCrossedAgainOnTheNextFailure()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Down, ConsecutiveFailures = 3 };

        Assert.False(_machine.NextTransition(schedule, _down, _check).CrossedFailureThreshold);
    }

    [Fact]
    public void TheThresholdIsNotCrossedBeforeItIsReached()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Up, ConsecutiveFailures = 0 };

        Assert.False(_machine.NextTransition(schedule, _down, _check).CrossedFailureThreshold);
    }

    [Fact]
    public void RecoveryIsReportedWhenDownBecomesUp()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Down, ConsecutiveFailures = 3 };
        var transition = _machine.NextTransition(schedule, _up, _check);

        Assert.True(transition.Recovered);
        Assert.Equal(CheckStatus.Up, transition.To);
    }

    [Fact]
    public void RecoveryIsReportedWhenDownBecomesDegraded()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Down, ConsecutiveFailures = 3 };
        var degraded = new ProbeOutcome(CheckStatus.Degraded, 900, 200, null, null, null);

        Assert.True(_machine.NextTransition(schedule, degraded, _check).Recovered);
    }

    [Fact]
    public void RecoveryIsNotReportedWhenTheCheckWasAlreadyUp()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Up };

        Assert.False(_machine.NextTransition(schedule, _up, _check).Recovered);
    }

    [Theory]
    [InlineData(CheckStatus.Paused)]
    [InlineData(CheckStatus.Maintenance)]
    public void SuspendedChecksComputeNoTransition(CheckStatus status)
    {
        var schedule = new CheckSchedule { LatestStatus = status, ConsecutiveFailures = 2 };
        var transition = _machine.NextTransition(schedule, _down, _check);

        Assert.Equal(status, transition.To);
        Assert.Equal(2, transition.ConsecutiveFailures);
        Assert.False(transition.CrossedFailureThreshold);
        Assert.False(transition.Recovered);
    }
}
