using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pulse.Web.Checking;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class CheckRunnerTests(PostgresFixture fixture)
{
    private static readonly ProbeOutcome _down = new(CheckStatus.Down, null, null, ErrorKind.Timeout, "timed out", null);
    private static readonly ProbeOutcome _up = new(CheckStatus.Up, 12, 200, null, null, null);

    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public async Task ADuplicateObservationForTheSameSlotIsASilentNoOp()
    {
        var checkId = await SeedAsync(failureThreshold: 1);
        var scheduledFor = DateTimeOffset.UtcNow;

        using var context = fixture.ContextFor(Guid.Empty);
        var runner = RunnerFor(context, _up);

        await runner.RunAsync(checkId, scheduledFor, CancellationToken.None);
        await runner.RunAsync(checkId, scheduledFor, CancellationToken.None);

        using var reader = fixture.ContextFor(_tenant);

        Assert.Single(await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());
    }

    [Fact]
    public async Task TheRunnerIsCallableWithoutTheSchedulerAndProducesAnObservation()
    {
        var checkId = await SeedAsync(failureThreshold: 1);
        var scheduledFor = DateTimeOffset.UtcNow;

        using var context = fixture.ContextFor(Guid.Empty);
        await RunnerFor(context, _up).RunAsync(checkId, scheduledFor, CancellationToken.None);

        using var reader = fixture.ContextFor(_tenant);
        var observation = Assert.Single(await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());

        Assert.Equal(CheckStatus.Up, observation.Status);
        Assert.Equal(200, observation.StatusCode);
        Assert.Equal(CheckStatus.Up, (await reader.CheckSchedules.SingleAsync(s => s.CheckId == checkId)).LatestStatus);
    }

    [Fact]
    public async Task CrossingTheFailureThresholdOpensExactlyOneIncident()
    {
        var checkId = await SeedAsync(failureThreshold: 2);

        using var context = fixture.ContextFor(Guid.Empty);

        // It answers once and then fails from there on. The first success matters: an outage is a
        // departure from a working state, so without one there is nothing for an incident to record.
        var runner = RunnerFor(context, _up, _down);
        var slot = DateTimeOffset.UtcNow;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            await runner.RunAsync(checkId, slot.AddSeconds(attempt * 60), CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var incident = Assert.Single(await reader.Incidents.Where(i => i.CheckId == checkId).ToListAsync());

        Assert.Null(incident.ResolvedAt);
        Assert.NotNull(incident.NotifiedAt);
        Assert.Equal(ErrorKind.Timeout, incident.LastErrorKind);
    }

    [Fact]
    public async Task RecoveryClosesTheOpenIncident()
    {
        var checkId = await SeedAsync(failureThreshold: 2);

        using var context = fixture.ContextFor(Guid.Empty);
        var runner = RunnerFor(context, _up, _down, _down, _up);
        var slot = DateTimeOffset.UtcNow;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            await runner.RunAsync(checkId, slot.AddSeconds(attempt * 60), CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var incident = Assert.Single(await reader.Incidents.Where(i => i.CheckId == checkId).ToListAsync());

        Assert.NotNull(incident.ResolvedAt);
        Assert.Equal(ResolutionReason.Recovered, incident.ResolutionReason);
    }

    [Fact]
    public async Task ADegradedAnswerCountsAsASuccessSoTheNeverAnsweredRuleStopsApplying()
    {
        // LastSuccessAt is what separates "down" from "never answered". A slow answer is still an
        // answer: if Degraded did not set it, a target that only ever responded slowly could never be
        // reported as having an outage at all.
        var checkId = await SeedAsync(failureThreshold: 2);

        using var context = fixture.ContextFor(Guid.Empty);
        var slow = new ProbeOutcome(CheckStatus.Degraded, 2400, 200, null, null, null);

        await RunnerFor(context, slow).RunAsync(checkId, DateTimeOffset.UtcNow, CancellationToken.None);

        using var reader = fixture.ContextFor(_tenant);

        Assert.NotNull((await reader.CheckSchedules.SingleAsync(s => s.CheckId == checkId)).LastSuccessAt);
    }

    [Fact]
    public async Task RecoveryArrivingWithNoOpenIncidentIsANoOp()
    {
        // Threshold 3, but only two failures - so the check is Down with no incident behind it. The
        // recovery that follows has nothing to close, and must not invent something to close.
        var checkId = await SeedAsync(failureThreshold: 3);

        using var context = fixture.ContextFor(Guid.Empty);
        var runner = RunnerFor(context, _up, _down, _down, _up);
        var slot = DateTimeOffset.UtcNow;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            await runner.RunAsync(checkId, slot.AddSeconds(attempt * 60), CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);

        Assert.Empty(await reader.Incidents.Where(i => i.CheckId == checkId).ToListAsync());
        Assert.Equal(CheckStatus.Up, (await reader.CheckSchedules.SingleAsync(s => s.CheckId == checkId)).LatestStatus);
    }

    [Fact]
    public async Task AnOutageIsDatedFromTheObservationsNotFromTheCurrentInterval()
    {
        // The start used to be derived: observedAt minus (failures - 1) times the check's CURRENT
        // interval. Widen an interval between two failures and the arithmetic dates the outage hours
        // early - the board then announces "for 2 hours" about a two-minute outage. The rows know when
        // they were; nothing needs deriving.
        var checkId = await SeedAsync(failureThreshold: 2);
        var slot = DateTimeOffset.UtcNow;

        using var context = fixture.ContextFor(Guid.Empty);
        var runner = RunnerFor(context, _up, _down, _down);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await runner.RunAsync(checkId, slot.AddSeconds(attempt * 60), CancellationToken.None);
        }

        // The interval is widened after the streak, exactly as a person editing the form would.
        using (var edit = fixture.ContextFor(_tenant))
        {
            (await edit.Checks.SingleAsync(c => c.Id == checkId)).IntervalSeconds = 3600;
            await edit.SaveChangesAsync();
        }

        using var reader = fixture.ContextFor(_tenant);
        var incident = Assert.Single(await reader.Incidents.Where(i => i.CheckId == checkId).ToListAsync());

        // The first failure was one minute after the first slot, and that is where the outage starts.
        Assert.Equal(slot.AddSeconds(60), incident.StartedAt, TimeSpan.FromSeconds(1));
    }

    private static CheckRunner RunnerFor(ApplicationDbContext context, params ProbeOutcome[] outcomes) =>
        new(context,
            [new FakeCheckProbe(outcomes)],
            new CheckStateMachine(),
            new ObservationRecorder(context),
            new IncidentService(context),
            new NextRunCalculator(TimeProvider.System),
            new EmailNotificationService(
                context,
                new RecordingEmailSender(),
                Options.Create(new EmailOptions()),
                TimeProvider.System,
                NullLogger<EmailNotificationService>.Instance),
            TimeProvider.System);

    private async Task<Guid> SeedAsync(int failureThreshold)
    {
        using var context = fixture.ContextFor(_tenant);
        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site { Id = Guid.NewGuid(), Name = $"site-{Guid.NewGuid()}", CreatedAt = DateTimeOffset.UtcNow },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "example.test",
            Path = "/",
            IntervalSeconds = 60,
            TimeoutMs = 5000,
            FailureThreshold = failureThreshold,
            IsEnabled = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = DateTimeOffset.UtcNow,
            LatestStatus = CheckStatus.Pending,
        });
        await context.SaveChangesAsync();

        return check.Id;
    }
}
