using Pulse.Web.Dashboard;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

// Availability is the one number a stranger reads off a public page and believes. These tests are
// about what the product is entitled to claim, not about arithmetic.
public sealed class UptimeTests
{
    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);

    [Fact]
    public void AnHourMeasuredWithFourMinutesDownReportsThatHourHonestly()
    {
        var coverage = Uptime.FromTotals(
            [
                (CheckStatus.Up, TimeSpan.FromMinutes(56)),
                (CheckStatus.Down, TimeSpan.FromMinutes(4)),
            ],
            label: _hour,
            measurable: _hour);

        Assert.Equal(_hour, coverage.Measured);
        Assert.Equal(TimeSpan.FromMinutes(4), coverage.Downtime);
        Assert.Equal(56d / 60 * 100, coverage.Percentage);
    }

    [Fact]
    public void ATargetThatNeverAnsweredPublishesNoAvailabilityRatherThanPerfectAvailability()
    {
        // A check stuck Unknown for the whole window has never once responded. Counting that as
        // measured time made it read 100%: the most flattering possible reading of the least
        // information the product can have.
        var coverage = Uptime.FromTotals([(CheckStatus.Unknown, _hour)], label: _hour, measurable: _hour);

        Assert.Equal(TimeSpan.Zero, coverage.Measured);
        Assert.Null(coverage.Percentage);
    }

    [Theory]
    [InlineData(CheckStatus.Unknown)]
    [InlineData(CheckStatus.Pending)]
    [InlineData(CheckStatus.Paused)]
    [InlineData(CheckStatus.Maintenance)]
    public void StatesThatMeasureNothingLeaveTheDenominatorEntirely(CheckStatus status)
    {
        // Half the window genuinely up, half in a state that observed nothing. The answer is 100%
        // over THIRTY minutes, not over sixty: the figure is the same either way, and only the
        // coverage tells the reader how much stands behind it.
        var coverage = Uptime.FromTotals(
            [(CheckStatus.Up, TimeSpan.FromMinutes(30)), (status, TimeSpan.FromMinutes(30))],
            label: _hour,
            measurable: _hour);

        Assert.Equal(TimeSpan.FromMinutes(30), coverage.Measured);
        Assert.Equal(100d, coverage.Percentage);
    }

    [Fact]
    public void DegradedIsStillAnAnswerAndCountsAsAvailable()
    {
        // Slow is not down. A degraded response reached the customer, so it belongs in the numerator;
        // otherwise raising a latency threshold would silently lower reported uptime.
        var coverage = Uptime.FromTotals(
            [(CheckStatus.Up, TimeSpan.FromMinutes(30)), (CheckStatus.Degraded, TimeSpan.FromMinutes(30))],
            label: _hour,
            measurable: _hour);

        Assert.Equal(_hour, coverage.Measured);
        Assert.Equal(100d, coverage.Percentage);
    }

    [Fact]
    public void AStretchNobodyMeasuredLeavesTheDenominatorInsteadOfCountingAsDowntime()
    {
        // Forty minutes observed inside a one-hour window, four of them failures. The last twenty
        // minutes produced no observations at all: treating them as downtime would report 60%.
        var coverage = Uptime.FromTotals(
            [
                (CheckStatus.Up, TimeSpan.FromMinutes(36)),
                (CheckStatus.Down, TimeSpan.FromMinutes(4)),
            ],
            label: _hour,
            measurable: _hour);

        Assert.Equal(TimeSpan.FromMinutes(40), coverage.Measured);
        Assert.Equal(90d, coverage.Percentage);
    }

    [Fact]
    public void AWindowWithNoObservationsAtAllReportsNoDataRatherThanFullAvailability()
    {
        var coverage = Uptime.FromTotals([], label: TimeSpan.FromDays(30), measurable: TimeSpan.FromDays(30));

        Assert.Equal(TimeSpan.Zero, coverage.Measured);
        Assert.Null(coverage.Percentage);
    }

    [Fact]
    public void AWindowBarelySampledReportsNoFigureRatherThanAFlatteringOne()
    {
        // Four minutes of observation against a thirty-day window. The arithmetic says 100%; quoting
        // it under a "30 days" label would be a claim about 30 days that four minutes cannot support.
        var coverage = Uptime.FromTotals([(CheckStatus.Up, TimeSpan.FromMinutes(4))], label: TimeSpan.FromDays(30), measurable: TimeSpan.FromDays(30));

        Assert.Equal(TimeSpan.FromMinutes(4), coverage.Measured);
        Assert.Null(coverage.Percentage);
    }

    [Fact]
    public void MeasuredTimeNeverExceedsTheWindowItIsQuotedAgainst()
    {
        // Slots are laid on a grid, but the ones at each end of a window straddle its boundary, so
        // the raw sum can overshoot. Reporting "62 minutes measured in the last hour" would deny its
        // own label.
        var coverage = Uptime.FromTotals([(CheckStatus.Up, TimeSpan.FromMinutes(62))], label: _hour, measurable: _hour);

        Assert.Equal(_hour, coverage.Measured);
        Assert.Equal(100d, coverage.Percentage);
    }

    [Fact]
    public void AvailabilityIsNeverNegative()
    {
        // A check created two minutes ago whose first probe failed holds one Down row standing for a
        // five-minute slot. Measured was clamped to the window and downtime was not, so the arithmetic
        // ran (150 - 300) / 150 and published MINUS ONE HUNDRED PER CENT - on a public page, to
        // strangers, about somebody's website.
        var young = Uptime.FromTotals(
            [(CheckStatus.Down, TimeSpan.FromMinutes(5))],
            label: TimeSpan.FromHours(24),
            measurable: TimeSpan.FromMinutes(2.5));

        // Two and a half minutes cannot speak for a day, so the honest answer is no figure at all -
        // and whatever the figure, downtime is a part of measured time and can never exceed it.
        Assert.Null(young.Percentage);
        Assert.True(young.Downtime <= young.Measured, "Downtime cannot exceed the time it was measured in.");

        // And where a figure IS printed, a slot straddling the boundary takes it to zero, never below.
        var straddling = Uptime.FromTotals(
            [(CheckStatus.Down, TimeSpan.FromMinutes(65))],
            label: TimeSpan.FromHours(1),
            measurable: TimeSpan.FromHours(1));

        Assert.Equal(0d, straddling.Percentage);
    }

    [Fact]
    public void AYoungCheckPublishesNoFigureUnderALabelItCannotSupport()
    {
        // The guard asks whether the data speaks for the WINDOW THE LABEL CLAIMS. Both callers passed
        // the measurable span instead - which shrinks in step with a young check - so the ratio was
        // always about one and the gate never fired. Six minutes of data was published as "100% over
        // 90 days", which is the exact claim this class exists to refuse.
        var coverage = Uptime.FromTotals(
            [(CheckStatus.Up, TimeSpan.FromMinutes(6))],
            label: TimeSpan.FromDays(90),
            measurable: TimeSpan.FromMinutes(6));

        Assert.Null(coverage.Percentage);
        Assert.Equal(TimeSpan.FromMinutes(6), coverage.Measured);
    }

    [Fact]
    public void AnAddressThatNeverAnsweredHasNoAvailabilityRatherThanZero()
    {
        // Probes only ever return Up, Degraded or Down - CheckStatus.Unknown is never written to a
        // result row. So ninety days of a mistyped hostname is ninety days of Down, and the page
        // printed "0% over 90 days of data" beside a badge reading "Never answered". Both cannot be
        // true. An outage is a departure from a working state; there was never a working state.
        var coverage = Uptime.FromTotals(
            [(CheckStatus.Down, TimeSpan.FromDays(90))],
            label: TimeSpan.FromDays(90),
            measurable: TimeSpan.FromDays(90),
            everAnswered: false);

        Assert.Null(coverage.Percentage);

        // The measurement itself is still kept. We know we asked and got nothing; we do not know it
        // was ever working, and that is the part we refuse to imply.
        Assert.Equal(TimeSpan.FromDays(90), coverage.Measured);
    }

    [Fact]
    public void TheNoteSeparatesNothingMeasuredFromNotEnoughMeasured()
    {
        Assert.Equal("nothing measured in the last 30 days", CoverageNote.For(TimeSpan.Zero, "30 days"));
        Assert.Contains("too little", CoverageNote.For(TimeSpan.FromMinutes(4), "30 days"), StringComparison.Ordinal);
    }

    [Fact]
    public void AMeasurementIsNeverDescribedAsZeroSeconds()
    {
        // The coverage note sits beside a percentage, so rounding a real measurement to "0 seconds"
        // would print a figure and deny its own evidence in the same sentence.
        Assert.Equal("under a second", Elapsed.Describe(TimeSpan.FromMilliseconds(400)));
    }
}
