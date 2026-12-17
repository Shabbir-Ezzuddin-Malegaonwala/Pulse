using Pulse.Web.Dashboard;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

public sealed class RollupTests
{
    private static readonly DateTimeOffset _now = new(2026, 8, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _siteId = Guid.NewGuid();

    [Theory]
    [InlineData(CheckStatus.Down, CheckStatus.Degraded, CheckStatus.Down)]
    [InlineData(CheckStatus.Degraded, CheckStatus.Unknown, CheckStatus.Degraded)]
    [InlineData(CheckStatus.Unknown, CheckStatus.Up, CheckStatus.Unknown)]
    [InlineData(CheckStatus.Up, CheckStatus.Up, CheckStatus.Up)]
    public void TheWorstEnabledCheckDecidesTheSite(CheckStatus first, CheckStatus second, CheckStatus expected)
    {
        var card = Rollup.ForSite(_siteId, "site", [Snapshot("a", first), Snapshot("b", second)], _now);

        Assert.Equal(expected, card.Status);
    }

    [Fact]
    public void PausedAndMaintenanceChecksAreExcludedFromTheRollUp()
    {
        var card = Rollup.ForSite(
            _siteId,
            "site",
            [Snapshot("paused", CheckStatus.Paused), Snapshot("maintenance", CheckStatus.Maintenance), Snapshot("live", CheckStatus.Up)],
            _now);

        Assert.Equal(CheckStatus.Up, card.Status);
        Assert.Null(card.Cause);
    }

    [Fact]
    public void ASiteWhoseChecksAreAllPausedOrInMaintenanceIsPaused()
    {
        var card = Rollup.ForSite(
            _siteId,
            "site",
            [Snapshot("paused", CheckStatus.Paused), Snapshot("maintenance", CheckStatus.Maintenance)],
            _now);

        Assert.Equal(CheckStatus.Paused, card.Status);
    }

    [Fact]
    public void ASiteWithNoEnabledChecksIsPaused()
    {
        // Same again: it said Unknown, so pausing every check on a site reported the pause back as
        // "Never answered" and filed it under the sites needing attention.
        var card = Rollup.ForSite(
            _siteId,
            "site",
            [Snapshot("disabled", CheckStatus.Up) with { IsEnabled = false }],
            _now);

        Assert.Equal(CheckStatus.Paused, card.Status);
        Assert.Equal(0, card.TotalCount);
        Assert.Null(card.Cause);
    }

    [Fact]
    public void ASiteWithNoChecksAtAllIsWaitingNotFailing()
    {
        // This asserted Unknown, which the badge renders as "Never answered". It was written to lock
        // in what the code did rather than to defend anything a person needs, and what the code did
        // was accuse every new account of a failure between naming a site and adding an address to it.
        Assert.Equal(CheckStatus.Pending, Rollup.ForSite(_siteId, "site", [], _now).Status);
    }

    [Fact]
    public void TheCauseIsTheWorstCheckNotMerelyTheFirst()
    {
        var card = Rollup.ForSite(
            _siteId,
            "site",
            [Snapshot("slow", CheckStatus.Degraded), Snapshot("broken", CheckStatus.Down)],
            _now);

        Assert.Equal("broken", card.Cause!.CheckName);
        Assert.Equal(CheckStatus.Down, card.Status);
    }

    [Fact]
    public void ATieOnStatusBreaksToTheCheckThatHasBeenInThatStateLongest()
    {
        var card = Rollup.ForSite(
            _siteId,
            "site",
            [
                Snapshot("recent", CheckStatus.Down) with { EnteredStateAt = _now.AddMinutes(-2) },
                Snapshot("oldest", CheckStatus.Down) with { EnteredStateAt = _now.AddMinutes(-30) },
            ],
            _now);

        Assert.Equal("oldest", card.Cause!.CheckName);
        Assert.Equal(TimeSpan.FromMinutes(30), card.Cause.Duration);
    }

    [Fact]
    public void ASiteThatIsUpCarriesNoCauseButStillCounts()
    {
        var card = Rollup.ForSite(_siteId, "site", [Snapshot("a", CheckStatus.Up), Snapshot("b", CheckStatus.Up)], _now);

        Assert.Null(card.Cause);
        Assert.Equal(2, card.HealthyCount);
        Assert.Equal(2, card.TotalCount);
    }

    [Fact]
    public void TheHeadlineLeadsWithTheWorstAnswer()
    {
        var availability = Rollup.Availability(
        [
            Card(CheckStatus.Down),
            Card(CheckStatus.Degraded),
            Card(CheckStatus.Up),
        ]);

        Assert.Equal("1 site down", availability.Headline);
        Assert.Equal(CheckStatus.Down, availability.Overall);
        Assert.Equal(1, availability.Healthy);
        Assert.Equal(1, availability.Degraded);
        Assert.Equal(1, availability.Down);
    }

    [Fact]
    public void TheHeadlinePluralisesAndFallsBackToTheCalmAnswer()
    {
        Assert.Equal("2 sites down", Rollup.Availability([Card(CheckStatus.Down), Card(CheckStatus.Down)]).Headline);
        Assert.Equal("All sites operational", Rollup.Availability([Card(CheckStatus.Up)]).Headline);
        Assert.Equal("1 site not yet reporting", Rollup.Availability([Card(CheckStatus.Unknown)]).Headline);
        Assert.Equal("No sites are being monitored", Rollup.Availability([]).Headline);
    }

    private static SiteCardViewModel Card(CheckStatus status) =>
        new(Guid.NewGuid(), "site", status, 0, 1, null);

    private static CheckSnapshot Snapshot(string name, CheckStatus status) =>
        new(Guid.NewGuid(), _siteId, "site", name, status, true, "detail", _now.AddMinutes(-5));

    [Fact]
    public void ASiteWithNoChecksIsNotAccusedOfNeverAnswering()
    {
        // The product's own first-run order is: name a site, then add addresses to it. Between those
        // two steps the site was badged "Never answered" and filed under affected, so every new user
        // was told they had a failure before they had asked us to watch anything. Nothing has failed;
        // nothing has been asked.
        var card = Rollup.ForSite(Guid.NewGuid(), "brand new", [], _now);

        Assert.NotEqual(CheckStatus.Unknown, card.Status);
        Assert.Equal(0, Rollup.Severity(card.Status));
    }

    [Fact]
    public void ASiteWhoseChecksAreAllPausedIsPausedRatherThanUnanswered()
    {
        // Pausing is a deliberate act that worked. Reporting it back as a fault teaches people that
        // the board is wrong, which is the one lesson this product cannot afford to teach.
        var paused = new[]
        {
            new CheckSnapshot(Guid.NewGuid(), _siteId, "site", "a", CheckStatus.Up, false, "detail", _now),
            new CheckSnapshot(Guid.NewGuid(), _siteId, "site", "b", CheckStatus.Down, false, "detail", _now),
        };

        var card = Rollup.ForSite(Guid.NewGuid(), "all paused", paused, _now);

        Assert.Equal(CheckStatus.Paused, card.Status);
        Assert.Equal(0, Rollup.Severity(card.Status));
    }
}
