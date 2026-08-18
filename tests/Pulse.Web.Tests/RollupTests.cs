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
    public void ASiteWithNoEnabledChecksIsUnknown()
    {
        var card = Rollup.ForSite(
            _siteId,
            "site",
            [Snapshot("disabled", CheckStatus.Up) with { IsEnabled = false }],
            _now);

        Assert.Equal(CheckStatus.Unknown, card.Status);
        Assert.Equal(0, card.TotalCount);
        Assert.Null(card.Cause);
    }

    [Fact]
    public void ASiteWithNoChecksAtAllIsUnknown()
    {
        Assert.Equal(CheckStatus.Unknown, Rollup.ForSite(_siteId, "site", [], _now).Status);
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
}
