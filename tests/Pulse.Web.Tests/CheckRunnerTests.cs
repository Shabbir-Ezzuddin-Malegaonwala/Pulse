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
        var runner = RunnerFor(context, _down);
        var slot = DateTimeOffset.UtcNow;

        for (var attempt = 0; attempt < 3; attempt++)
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
        var runner = RunnerFor(context, _down, _down, _up);
        var slot = DateTimeOffset.UtcNow;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await runner.RunAsync(checkId, slot.AddSeconds(attempt * 60), CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var incident = Assert.Single(await reader.Incidents.Where(i => i.CheckId == checkId).ToListAsync());

        Assert.NotNull(incident.ResolvedAt);
        Assert.Equal(ResolutionReason.Recovered, incident.ResolutionReason);
    }

    private static CheckRunner RunnerFor(ApplicationDbContext context, params ProbeOutcome[] outcomes) =>
        new(context,
            [new FakeCheckProbe(outcomes)],
            new CheckStateMachine(),
            new ObservationRecorder(context),
            new IncidentService(context),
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
            RetryDelaySeconds = 10,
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
