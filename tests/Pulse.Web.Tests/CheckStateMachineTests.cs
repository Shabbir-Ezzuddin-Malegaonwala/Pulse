using Pulse.Web.Checking;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

public sealed class CheckStateMachineTests
{
    private static readonly ProbeOutcome _down = new(CheckStatus.Down, null, null, ErrorKind.Timeout, null, null);
    private static readonly ProbeOutcome _up = new(CheckStatus.Up, 12, 200, null, null, null);

    private readonly CheckStateMachine _machine = new();
    private readonly Check _check = new() { Host = "example.test", IntervalSeconds = 60, FailureThreshold = 3 };

    // A check that has answered at least once. Without LastSuccessAt these fixtures describe a state
    // that cannot occur — reported as Up while never having succeeded — and the machine now says so.
    private static CheckSchedule Answered(CheckStatus latest, int failures = 0) => new()
    {
        LatestStatus = latest,
        ConsecutiveFailures = failures,
        LastSuccessAt = new DateTimeOffset(2026, 8, 25, 9, 0, 0, TimeSpan.Zero),
    };

    [Fact]
    public void DegradedIsAnAnswerSoItClearsTheFailureCountLikeAnySuccess()
    {
        // Slow is not down. If Degraded did not count as an answer, a check sitting just above its
        // latency threshold would accumulate failures and eventually be declared an outage while it
        // was answering every single time.
        var transition = _machine.NextTransition(
            Answered(CheckStatus.Down, failures: 2),
            new ProbeOutcome(CheckStatus.Degraded, 2400, 200, null, null, null),
            _check);

        Assert.Equal(0, transition.ConsecutiveFailures);
        Assert.True(transition.Recovered);
    }

    [Fact]
    public void AStreakThatOvershootsTheThresholdStillRaisesAnOutage()
    {
        // The test was equality, so a streak that PASSED the threshold without landing on it never
        // crossed at all - no incident, no alert, ever again for that outage. Two ordinary ways in:
        // lower the threshold while a check is failing, or pause a failing check and resume it, since
        // ConsecutiveFailures survives both.
        var transition = _machine.NextTransition(Answered(CheckStatus.Down, failures: 7), _down, _check);

        Assert.True(transition.ConsecutiveFailures > _check.FailureThreshold);
        Assert.True(transition.CrossedFailureThreshold, "A streak past the threshold must still raise an outage.");
    }

    [Fact]
    public void AFailureIncrementsTheConsecutiveCount()
    {
        var schedule = Answered(CheckStatus.Up, failures: 1);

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
        var schedule = Answered(CheckStatus.Up, failures: 2);

        Assert.True(_machine.NextTransition(schedule, _down, _check).CrossedFailureThreshold);
    }

    [Fact]
    public void OnceThresholdIsReachedEveryFurtherFailureStillReportsItAsCrossed()
    {
        // This test used to assert the opposite, because the machine tested for equality. That was a
        // second line of defence against opening two incidents - and it became a hole, because a
        // streak that overshot the threshold never crossed it at all and the customer heard nothing.
        //
        // Opening exactly one incident is guaranteed where it belongs: IncidentService looks for an
        // open one before creating another, and CheckRunnerTests.CrossingTheFailureThresholdOpens-
        // ExactlyOneIncident proves it end to end.
        var schedule = Answered(CheckStatus.Down, failures: 3);

        Assert.True(_machine.NextTransition(schedule, _down, _check).CrossedFailureThreshold);
    }

    [Fact]
    public void TheThresholdIsNotCrossedBeforeItIsReached()
    {
        var schedule = Answered(CheckStatus.Up);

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

    [Fact]
    public void ATargetThatHasNeverAnsweredIsNotCalledDown()
    {
        // Wikipedia answering a monitoring probe with 403 is not an outage; it is a refusal. So is a
        // mistyped address. Neither has ever been observed working, so neither can have stopped.
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Pending, ConsecutiveFailures = 0 };

        Assert.Equal(CheckStatus.Unknown, _machine.NextTransition(schedule, _down, _check).To);
    }

    [Fact]
    public void ATargetThatHasNeverAnsweredOpensNoIncidentHoweverOftenItFails()
    {
        var schedule = new CheckSchedule { LatestStatus = CheckStatus.Unknown };

        // Run it past the threshold and well beyond: an outage still never begins.
        for (var attempt = 1; attempt <= _check.FailureThreshold + 3; attempt++)
        {
            var transition = _machine.NextTransition(schedule, _down, _check);

            Assert.False(transition.CrossedFailureThreshold);
            Assert.Equal(CheckStatus.Unknown, transition.To);

            schedule.LatestStatus = transition.To;
            schedule.ConsecutiveFailures = transition.ConsecutiveFailures;
        }

        Assert.Equal(_check.FailureThreshold + 3, schedule.ConsecutiveFailures);
    }

    [Fact]
    public void OnceATargetHasAnsweredTheSameFailureBecomesAnOutage()
    {
        // The contrast that gives the rule its meaning: identical failures, opposite verdicts,
        // decided only by whether this address was ever seen working.
        var never = new CheckSchedule { LatestStatus = CheckStatus.Unknown, ConsecutiveFailures = 2 };
        var answered = Answered(CheckStatus.Up, failures: 2);

        Assert.False(_machine.NextTransition(never, _down, _check).CrossedFailureThreshold);
        Assert.True(_machine.NextTransition(answered, _down, _check).CrossedFailureThreshold);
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
