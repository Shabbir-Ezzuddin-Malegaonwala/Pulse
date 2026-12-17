using Pulse.Web.Checking;
using Pulse.Web.Domain;
using Pulse.Web.Management;
using Pulse.Web.Probing;

namespace Pulse.Web.Tests;

// The key that decides whether a slot has been answered is (CheckId, ScheduledFor). Every read
// ordered by CheckedAt instead, so a probe that started late or was retried put the two orderings
// into disagreement - the concurrency guarantee in SPEC-04 Part 7 protected a key nothing read by.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class ObservationOrderTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public async Task TheLatestObservationIsTheLatestSlotEvenWhenAnEarlierSlotWasWrittenLast()
    {
        // Slot 12:02 answered quickly; slot 12:03 was a slow probe that finished after it. Ordering by
        // the write time makes 12:02 the "current" state and shows a stale answer as the live one.
        var checkId = await SeedAsync(
            (Slot: _now.AddMinutes(2), Wrote: _now.AddMinutes(9), Status: CheckStatus.Up),
            (Slot: _now.AddMinutes(3), Wrote: _now.AddMinutes(4), Status: CheckStatus.Down));

        using var context = fixture.ContextFor(_tenant);
        var detail = await new CheckService(
            context,
            new CheckTargetParser(),
            new EndpointValidator(new FakeDnsResolver(), allowLoopback: true),
            new NextRunCalculator(new FixedTimeProvider(_now)),
            new IncidentService(context),
            new FixedTimeProvider(_now)).DetailAsync(checkId, CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(CheckStatus.Down, detail.Observations[0].Status);
    }

    private async Task<Guid> SeedAsync(params (DateTimeOffset Slot, DateTimeOffset Wrote, CheckStatus Status)[] rows)
    {
        using var context = fixture.ContextFor(_tenant);
        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site { Id = Guid.NewGuid(), Name = $"site-{Guid.NewGuid()}", CreatedAt = _now },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "order.example",
            Path = "/",
            IntervalSeconds = 60,
            TimeoutMs = 5000,
            FailureThreshold = 2,
            IsEnabled = true,
            CreatedAt = _now,
        };

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = _now.AddMinutes(4),
            LatestStatus = CheckStatus.Down,
            LastSuccessAt = _now,
        });

        foreach (var (slot, wrote, status) in rows)
        {
            context.CheckResults.Add(new CheckResult
            {
                CheckId = check.Id,
                ScheduledFor = slot,
                CheckedAt = wrote,
                Status = status,
                IntervalSeconds = 60,
                ResponseMs = status is CheckStatus.Down ? null : 42,
                StatusCode = status is CheckStatus.Down ? 502 : 200,
                ErrorKind = status is CheckStatus.Down ? ErrorKind.Http : null,
            });
        }

        await context.SaveChangesAsync();

        return check.Id;
    }

}
