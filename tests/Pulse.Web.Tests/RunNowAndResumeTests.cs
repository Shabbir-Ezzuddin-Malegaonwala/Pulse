using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pulse.Web.Checking;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Notifications;

namespace Pulse.Web.Tests;

// Both of these are ways a signed-in user could make the server open connections to a host of their
// choosing, as often as they asked - and both wrote observations off the check's sampling grid.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class RunNowAndResumeTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = new(2026, 9, 9, 12, 0, 30, TimeSpan.Zero);

    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public async Task PressingRunNowTwiceProducesOneObservationAndOneProbe()
    {
        // SPEC-04 C-08 has always said this. It was not true: the slot was wall-clock time, so every
        // press had its own primary key, and the second press ran the state machine and the incident
        // path over again on a reading nobody could see.
        var checkId = await SeedAsync();
        var probe = new CountingProbe();

        using (var context = fixture.ContextFor(Guid.Empty))
        {
            var runner = RunnerFor(context, probe);

            Assert.True(await runner.RunNowAsync(checkId, CancellationToken.None));
            Assert.False(await runner.RunNowAsync(checkId, CancellationToken.None));
        }

        using var reader = fixture.ContextFor(_tenant);
        var results = await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync();

        Assert.Single(results);

        // The row is the visible half. The connection is the half that costs somebody else.
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task RunNowLandsOnTheChecksOwnGridRatherThanOnTheInstantOfThePress()
    {
        // 12:00:30, one-minute check due at 12:01:00. The slot it is inside is 12:00:00.
        var checkId = await SeedAsync();

        using (var context = fixture.ContextFor(Guid.Empty))
        {
            await RunnerFor(context, new CountingProbe()).RunNowAsync(checkId, CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var result = await reader.CheckResults.SingleAsync(r => r.CheckId == checkId);

        Assert.Equal(new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero), result.ScheduledFor);
    }

    [Fact]
    public async Task RunNowOnABrandNewCheckDoesNotRecordItBeforeTheCheckExisted()
    {
        // A check created moments ago has its first run still ahead of it, so the grid point before
        // that one falls before the check was created. The observation would be filed at a time we were
        // not watching, and the uptime window - which starts at the check's creation - would then
        // exclude the reading the button had just taken. Seen by pressing the button in a browser; no
        // test would have found it, because every fixture seeds a check that already has a past.
        // The offset must be less than a whole interval, which is what CheckService actually produces:
        // NextRunAt = CreatedAt + hash(id) % interval. At exactly one interval the previous grid point
        // lands on the creation moment and the bug does not appear - which is how the first version of
        // this test passed against the broken code.
        var checkId = await SeedAsync(createdAt: _now, nextRunAt: _now.AddSeconds(50));

        using (var context = fixture.ContextFor(Guid.Empty))
        {
            await RunnerFor(context, new CountingProbe()).RunNowAsync(checkId, CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var result = await reader.CheckResults.SingleAsync(r => r.CheckId == checkId);
        var check = await reader.Checks.SingleAsync(c => c.Id == checkId);

        Assert.True(
            result.ScheduledFor >= check.CreatedAt,
            FormattableString.Invariant($"Observation filed at {result.ScheduledFor}, before the check existed at {check.CreatedAt}."));
    }

    [Fact]
    public async Task ResumingAPausedCheckDoesNotBringItsNextRunForward()
    {
        // Resuming set NextRunAt to this instant, so pause-resume-pause-resume was an unmetered way to
        // make us probe a chosen target, and it took the check off its grid for good.
        var checkId = await SeedAsync();

        using (var context = fixture.ContextFor(_tenant))
        {
            var service = ServiceFor(context);

            await service.SetEnabledAsync(checkId, isEnabled: false, CancellationToken.None);
            await service.SetEnabledAsync(checkId, isEnabled: true, CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var schedule = await reader.CheckSchedules.SingleAsync(s => s.CheckId == checkId);

        Assert.True(
            schedule.NextRunAt > _now,
            FormattableString.Invariant($"Resuming scheduled a run at {schedule.NextRunAt}, at or before {_now}."));

        // On the lattice, not merely in the future.
        Assert.Equal(0, schedule.NextRunAt.Second);
    }

    [Fact]
    public async Task ResumingStartsConfirmationAgainRatherThanContinuingAnOldStreak()
    {
        // Failures counted before a pause say nothing about now - we stopped looking. Carrying the
        // count over would confirm an outage on the very first failure after a resume, on the strength
        // of observations from another era.
        var checkId = await SeedAsync();

        using (var context = fixture.ContextFor(_tenant))
        {
            (await context.CheckSchedules.SingleAsync(s => s.CheckId == checkId)).ConsecutiveFailures = 7;
            await context.SaveChangesAsync();
        }

        using (var context = fixture.ContextFor(_tenant))
        {
            var service = ServiceFor(context);

            await service.SetEnabledAsync(checkId, isEnabled: false, CancellationToken.None);
            await service.SetEnabledAsync(checkId, isEnabled: true, CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);

        Assert.Equal(0, (await reader.CheckSchedules.SingleAsync(s => s.CheckId == checkId)).ConsecutiveFailures);
    }

    [Fact]
    public async Task DisablingACheckClosesTheIncidentItWouldOtherwiseStrandForever()
    {
        // The runner returns early on a disabled check, so nothing downstream can ever resolve this.
        // SPEC-04 C-07 and SPEC-05 E-12 both described the behaviour and SPEC-05 marked it tested;
        // a grep for ResolutionReason.Disabled found no use of it anywhere in the product.
        var checkId = await SeedAsync();

        using (var context = fixture.ContextFor(_tenant))
        {
            context.Incidents.Add(new Incident
            {
                Id = Guid.NewGuid(),
                CheckId = checkId,
                StartedAt = _now.AddHours(-2),
                ConfirmedAt = _now.AddHours(-2),
                LastErrorKind = ErrorKind.Tcp,
            });
            await context.SaveChangesAsync();
        }

        using (var context = fixture.ContextFor(_tenant))
        {
            await ServiceFor(context).SetEnabledAsync(checkId, isEnabled: false, CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);
        var incident = await reader.Incidents.SingleAsync(i => i.CheckId == checkId);

        Assert.NotNull(incident.ResolvedAt);
        Assert.Equal(ResolutionReason.Disabled, incident.ResolutionReason);
    }

    [Fact]
    public async Task DeletingACheckTakesItsHistoryWithItInMoreThanOneTransaction()
    {
        // The batch size is 10,000, so 25,000 rows proves the loop runs more than once and that the
        // remainder is not left behind - the shape that used to be a single cascade of every row a
        // check had ever produced.
        var checkId = await SeedAsync();

        using (var context = fixture.ContextFor(_tenant))
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "CheckResult" ("CheckId", "TenantId", "ScheduledFor", "CheckedAt", "Status",
                                           "IntervalSeconds", "ObservedFrom")
                SELECT {checkId}, {_tenant}, {_now} - make_interval(secs => n * 60), {_now}, 1, 60, 'local'
                FROM generate_series(1, 25000) AS n
                """);
        }

        using (var context = fixture.ContextFor(_tenant))
        {
            await ServiceFor(context).DeleteAsync(checkId, CancellationToken.None);
        }

        using var reader = fixture.ContextFor(_tenant);

        Assert.Empty(await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());
        Assert.Empty(await reader.Checks.Where(c => c.Id == checkId).ToListAsync());
    }

    [Fact]
    public async Task ASiteWithHistoryCanStillBeDeleted()
    {
        // Changing the CheckResult foreign key to RESTRICT stopped a delete from quietly cascading
        // into a hundred million rows - and broke site deletion, which still did a bare Remove and
        // relied on that cascade. Deleting a site with a single observation threw, so the page 500'd
        // and the site could not be removed at all. A fix that makes a feature crash is not a fix.
        var checkId = await SeedAsync();

        using (var seed = fixture.ContextFor(_tenant))
        {
            seed.CheckResults.Add(new CheckResult
            {
                CheckId = checkId,
                ScheduledFor = _now.AddMinutes(-5),
                CheckedAt = _now.AddMinutes(-5),
                Status = CheckStatus.Up,
                IntervalSeconds = 60,
                ResponseMs = 42,
                StatusCode = 200,
            });
            await seed.SaveChangesAsync();
        }

        Guid siteId;

        using (var context = fixture.ContextFor(_tenant))
        {
            siteId = await context.Checks.Where(c => c.Id == checkId).Select(c => c.SiteId).SingleAsync();

            var sites = new Pulse.Web.Management.SiteService(context, new FixedTimeProvider(_now));

            Assert.True(await sites.DeleteAsync(siteId, CancellationToken.None));
        }

        using var reader = fixture.ContextFor(_tenant);

        Assert.Empty(await reader.Sites.Where(s => s.Id == siteId).ToListAsync());
        Assert.Empty(await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());
    }

    private static CheckRunner RunnerFor(ApplicationDbContext context, ICheckProbe probe) =>
        new(context,
            [probe],
            new CheckStateMachine(),
            new ObservationRecorder(context),
            new IncidentService(context),
            new NextRunCalculator(new FixedTimeProvider(_now)),
            new EmailNotificationService(
                context,
                new RecordingEmailSender(),
                Options.Create(new EmailOptions()),
                new FixedTimeProvider(_now),
                NullLogger<EmailNotificationService>.Instance),
            new FixedTimeProvider(_now));

    private static Pulse.Web.Management.CheckService ServiceFor(ApplicationDbContext context) =>
        new(context,
            new Pulse.Web.Management.CheckTargetParser(),
            new Pulse.Web.Probing.EndpointValidator(new FakeDnsResolver(), allowLoopback: true),
            new NextRunCalculator(new FixedTimeProvider(_now)),
            new IncidentService(context),
            new FixedTimeProvider(_now));

    private Task<Guid> SeedAsync() => SeedAsync(_now.AddDays(-1), new DateTimeOffset(2026, 9, 9, 12, 1, 0, TimeSpan.Zero));

    private async Task<Guid> SeedAsync(DateTimeOffset createdAt, DateTimeOffset nextRunAt)
    {
        using var context = fixture.ContextFor(_tenant);
        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site { Id = Guid.NewGuid(), Name = $"site-{Guid.NewGuid()}", CreatedAt = _now },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "example.test",
            Path = "/",
            IntervalSeconds = 60,
            TimeoutMs = 5000,
            FailureThreshold = 2,
            IsEnabled = true,
            CreatedAt = createdAt,
        };

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = nextRunAt,
            LatestStatus = CheckStatus.Up,
            LastSuccessAt = _now.AddMinutes(-1),
        });
        await context.SaveChangesAsync();

        return check.Id;
    }

    private sealed class CountingProbe : ICheckProbe
    {
        public int Calls { get; private set; }

        public bool CanProbe(CheckKind kind) => true;

        public Task<ProbeOutcome> ProbeAsync(Check check, CancellationToken cancellationToken)
        {
            Calls++;

            return Task.FromResult(new ProbeOutcome(CheckStatus.Up, 12, 200, null, null, null));
        }
    }
}
