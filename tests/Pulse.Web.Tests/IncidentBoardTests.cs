using Microsoft.EntityFrameworkCore;
using Pulse.Web.Domain;
using Pulse.Web.Incidents;

namespace Pulse.Web.Tests;

// Where a person goes after the email. Before this page existed, an outage appeared on the dashboard,
// scrolled away as newer readings arrived, and left nowhere to answer "what broke, when, and what did
// we do about it" - which is most of the job once something has actually broken.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class IncidentBoardTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = new(2026, 9, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public async Task AnOutageNobodyHasPickedUpIsTheFirstThingOnTheBoard()
    {
        // Three groups rather than one list sorted by time, because within a week the one thing that
        // needs somebody is buried under everything that no longer does.
        var checkId = await SeedCheckAsync();
        await SeedIncidentAsync(checkId, startedAt: _now.AddMinutes(-30), resolvedAt: null);
        await SeedIncidentAsync(checkId, startedAt: _now.AddDays(-2), resolvedAt: _now.AddDays(-2).AddHours(1));

        using var context = fixture.ContextFor(_tenant);
        var board = await BoardFor(context).BoardAsync(CancellationToken.None);

        Assert.Single(board.NeedingAttention);
        Assert.Empty(board.BeingWorkedOn);
        Assert.Single(board.Resolved);
    }

    [Fact]
    public async Task SayingYouAreOnItMovesTheOutageOffTheUnclaimedList()
    {
        // It does not close anything. The check decides that when the address answers again - saying
        // otherwise would let a person mark a site healthy while it was still down.
        var checkId = await SeedCheckAsync();
        var incidentId = await SeedIncidentAsync(checkId, startedAt: _now.AddMinutes(-30), resolvedAt: null);

        using var context = fixture.ContextFor(_tenant);
        var board = BoardFor(context);

        Assert.True(await board.AcknowledgeAsync(incidentId, "rita@example.com", "deploy went wrong", CancellationToken.None));

        var after = await board.BoardAsync(CancellationToken.None);

        Assert.Empty(after.NeedingAttention);
        var claimed = Assert.Single(after.BeingWorkedOn);
        Assert.Equal("rita@example.com", claimed.AcknowledgedBy);
        Assert.True(claimed.IsOpen);
    }

    [Fact]
    public async Task TheSecondPersonToClaimTheSameOutageDoesNotOverwriteTheFirst()
    {
        // Two people opening the same alert at once is the normal case, not a mistake. The first name
        // stays, because it is the one the next person should ask.
        var checkId = await SeedCheckAsync();
        var incidentId = await SeedIncidentAsync(checkId, startedAt: _now.AddMinutes(-30), resolvedAt: null);

        using var context = fixture.ContextFor(_tenant);
        var board = BoardFor(context);

        Assert.True(await board.AcknowledgeAsync(incidentId, "first@example.com", null, CancellationToken.None));
        Assert.False(await board.AcknowledgeAsync(incidentId, "second@example.com", null, CancellationToken.None));

        var detail = await board.DetailAsync(incidentId, CancellationToken.None);

        Assert.Equal("first@example.com", detail!.Incident.AcknowledgedBy);
    }

    [Fact]
    public async Task AnOutageThatIsAlreadyOverCannotBePickedUp()
    {
        var checkId = await SeedCheckAsync();
        var incidentId = await SeedIncidentAsync(checkId, _now.AddDays(-1), _now.AddDays(-1).AddHours(2));

        using var context = fixture.ContextFor(_tenant);

        Assert.False(await BoardFor(context).AcknowledgeAsync(incidentId, "late@example.com", null, CancellationToken.None));
    }

    [Fact]
    public async Task TheTimelineIsInTheOrderItHappenedAndDatesTheOutageFromTheFirstFailure()
    {
        // Not from when it was confirmed. A customer counting minutes of downtime counts from the
        // moment it stopped working, and so do we.
        var checkId = await SeedCheckAsync();
        var startedAt = _now.AddMinutes(-40);
        var incidentId = await SeedIncidentAsync(checkId, startedAt, resolvedAt: _now.AddMinutes(-10));

        using var context = fixture.ContextFor(_tenant);
        var detail = await BoardFor(context).DetailAsync(incidentId, CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(startedAt, detail.Timeline[0].At);
        Assert.Contains("First failure", detail.Timeline[0].What, StringComparison.Ordinal);
        Assert.Equal([.. detail.Timeline.Select(t => t.At).Order()], [.. detail.Timeline.Select(t => t.At)]);
        Assert.Equal(TimeSpan.FromMinutes(30), detail.Incident.Duration);
    }

    [Fact]
    public async Task TheReadingsEitherSideOfTheOutageAreShownAndMarked()
    {
        // The last good reading before it broke and the first good one after are what tell a reader
        // this was real and not our own network. Both are outside the outage, so both must appear.
        var checkId = await SeedCheckAsync();
        var startedAt = _now.AddMinutes(-30);
        var resolvedAt = _now.AddMinutes(-10);
        var incidentId = await SeedIncidentAsync(checkId, startedAt, resolvedAt);

        using (var seed = fixture.ContextFor(_tenant))
        {
            seed.CheckResults.Add(Result(checkId, startedAt.AddMinutes(-5), CheckStatus.Up));
            seed.CheckResults.Add(Result(checkId, startedAt.AddMinutes(5), CheckStatus.Down));
            seed.CheckResults.Add(Result(checkId, resolvedAt.AddMinutes(5), CheckStatus.Up));
            await seed.SaveChangesAsync();
        }

        using var context = fixture.ContextFor(_tenant);
        var detail = await BoardFor(context).DetailAsync(incidentId, CancellationToken.None);

        Assert.Equal(3, detail!.Observations.Count);
        Assert.Single(detail.Observations, o => o.WithinIncident);
        Assert.Equal(2, detail.Observations.Count(o => !o.WithinIncident));
    }

    [Fact]
    public async Task ManyOpenOutagesDoNotMakeThePageDenyThatAnyHaveEverEnded()
    {
        // The board read a fixed number of rows ordered open-first and then split them into three
        // groups in memory. With enough open outages the resolved ones never came back, and the page
        // printed "No outage has ended yet, because none has started" over a database full of them -
        // the exact class of false statement this product exists to avoid.
        // One check may hold only one open incident at a time - a unique index enforces it, and it is
        // the right rule. A hundred simultaneous outages therefore means a hundred checks, which is
        // exactly what a Professional account has.
        for (var i = 0; i < 120; i++)
        {
            await SeedIncidentAsync(await SeedCheckAsync(), _now.AddMinutes(-i - 1), resolvedAt: null);
        }

        await SeedIncidentAsync(await SeedCheckAsync(), _now.AddDays(-3), _now.AddDays(-3).AddHours(1));

        using var context = fixture.ContextFor(_tenant);
        var board = await BoardFor(context).BoardAsync(CancellationToken.None);

        Assert.NotEmpty(board.Resolved);
        Assert.NotEmpty(board.NeedingAttention);
    }

    [Fact]
    public async Task TheLongestOutageToHaveEndedRecentlyIsNotCrowdedOffTheList()
    {
        // Resolved outages were ordered by when they STARTED, so a week-long outage that finished this
        // morning fell behind fifty shorter ones that began more recently. The longest and most recent
        // thing to have happened, missing from the list of what has happened.
        var old = await SeedCheckAsync();

        await SeedIncidentAsync(old, _now.AddDays(-7), _now.AddMinutes(-5));

        for (var i = 0; i < 60; i++)
        {
            await SeedIncidentAsync(await SeedCheckAsync(), _now.AddHours(-2).AddMinutes(i), _now.AddHours(-1).AddMinutes(i));
        }

        using var context = fixture.ContextFor(_tenant);
        var board = await BoardFor(context).BoardAsync(CancellationToken.None);

        Assert.Contains(board.Resolved, r => r.CheckId == old);
    }

    [Fact]
    public async Task TheLastGoodReadingBeforeTheOutageSurvivesALongOne()
    {
        // The page says it exists to show the reading either side. Ordering by newest and taking forty
        // discarded the pre-outage shoulder first, so on any outage with more than forty readings in
        // it the one row that proves the address was working beforehand was the first thing dropped.
        var checkId = await SeedCheckAsync();
        var startedAt = _now.AddMinutes(-90);
        var incidentId = await SeedIncidentAsync(checkId, startedAt, resolvedAt: _now.AddMinutes(-5));

        using (var seed = fixture.ContextFor(_tenant))
        {
            seed.CheckResults.Add(Result(checkId, startedAt.AddMinutes(-1), CheckStatus.Up));

            for (var minute = 0; minute < 80; minute++)
            {
                seed.CheckResults.Add(Result(checkId, startedAt.AddMinutes(minute), CheckStatus.Down));
            }

            await seed.SaveChangesAsync();
        }

        using var context = fixture.ContextFor(_tenant);
        var detail = await BoardFor(context).DetailAsync(incidentId, CancellationToken.None);

        Assert.Contains(detail!.Observations, o => !o.WithinIncident && o.Status == CheckStatus.Up);
    }

    [Fact]
    public async Task OneAccountCannotOpenAnotherAccountsIncident()
    {
        var checkId = await SeedCheckAsync();
        var incidentId = await SeedIncidentAsync(checkId, _now.AddMinutes(-30), resolvedAt: null);

        using var stranger = fixture.ContextFor(Guid.NewGuid());

        Assert.Null(await BoardFor(stranger).DetailAsync(incidentId, CancellationToken.None));
    }

    private static IncidentBoard BoardFor(Pulse.Web.Data.ApplicationDbContext context) =>
        new(context, new FixedTimeProvider(_now));

    private static CheckResult Result(Guid checkId, DateTimeOffset at, CheckStatus status) => new()
    {
        CheckId = checkId,
        ScheduledFor = at,
        CheckedAt = at,
        Status = status,
        IntervalSeconds = 60,
        ResponseMs = status is CheckStatus.Down ? null : 42,
        StatusCode = status is CheckStatus.Down ? 502 : 200,
        ErrorKind = status is CheckStatus.Down ? ErrorKind.Http : null,
    };

    private async Task<Guid> SeedCheckAsync()
    {
        using var context = fixture.ContextFor(_tenant);
        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site { Id = Guid.NewGuid(), Name = $"site-{Guid.NewGuid()}", CreatedAt = _now.AddDays(-30) },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "incident.example",
            Path = "/",
            IntervalSeconds = 60,
            TimeoutMs = 5000,
            FailureThreshold = 2,
            IsEnabled = true,
            CreatedAt = _now.AddDays(-30),
        };

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = _now.AddMinutes(1),
            LatestStatus = CheckStatus.Down,
            LastSuccessAt = _now.AddHours(-1),
        });
        await context.SaveChangesAsync();

        return check.Id;
    }

    private async Task<Guid> SeedIncidentAsync(Guid checkId, DateTimeOffset startedAt, DateTimeOffset? resolvedAt)
    {
        using var context = fixture.ContextFor(_tenant);
        var incident = new Incident
        {
            Id = Guid.NewGuid(),
            CheckId = checkId,
            StartedAt = startedAt,
            ConfirmedAt = startedAt.AddMinutes(1),
            ResolvedAt = resolvedAt,
            ResolutionReason = resolvedAt is null ? null : ResolutionReason.Recovered,
            LastErrorKind = ErrorKind.Http,
            NotifiedAt = startedAt.AddMinutes(1),
        };

        context.Incidents.Add(incident);
        await context.SaveChangesAsync();

        return incident.Id;
    }
}
