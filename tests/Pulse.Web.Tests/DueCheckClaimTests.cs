using Microsoft.EntityFrameworkCore;
using Pulse.Web.Checking;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

// The scheduler claims a schedule before probing it. Rescheduling afterwards left the row looking
// due for the whole time the probe ran, so with a parallel loop the next tick picked the same check
// up again - a ninety-second probe launched ninety times at one customer's target. The claim also
// has to be a conditional write rather than a mutation, because the schedule was loaded by another
// scope's context: assigning to it there and calling SaveChanges writes nothing at all, silently.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class DueCheckClaimTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public async Task ClaimingMovesTheScheduleOnEvenThoughItWasLoadedByAnotherContext()
    {
        var checkId = await SeedAsync(dueAt: _now);
        var loaded = await LoadThroughOneContextAsync();

        // A different context, exactly as the scheduler does it: the batch is read in one scope and
        // each check is then handled in its own.
        using (var other = fixture.ContextFor(Guid.Empty))
        {
            var claimed = await new DueCheckProvider(other, new FixedTimeProvider(_now))
                .ClaimAsync(loaded, _now.AddSeconds(60), CancellationToken.None);

            Assert.True(claimed);
        }

        using var reader = fixture.ContextFor(_tenant);
        var schedule = await reader.CheckSchedules.SingleAsync(s => s.CheckId == checkId);

        Assert.Equal(_now.AddSeconds(60), schedule.NextRunAt);
    }

    [Fact]
    public async Task OnlyOneWorkerCanClaimTheSameSlot()
    {
        await SeedAsync(dueAt: _now);
        var loaded = await LoadThroughOneContextAsync();

        using var first = fixture.ContextFor(Guid.Empty);
        using var second = fixture.ContextFor(Guid.Empty);

        var won = await new DueCheckProvider(first, new FixedTimeProvider(_now))
            .ClaimAsync(loaded, _now.AddSeconds(60), CancellationToken.None);

        // The second worker still holds the schedule as it was read, before the first claim landed.
        var lost = await new DueCheckProvider(second, new FixedTimeProvider(_now))
            .ClaimAsync(loaded, _now.AddSeconds(60), CancellationToken.None);

        Assert.True(won);
        Assert.False(lost);
    }

    [Fact]
    public async Task AClaimedCheckIsNoLongerDue()
    {
        await SeedAsync(dueAt: _now);
        var loaded = await LoadThroughOneContextAsync();

        using var context = fixture.ContextFor(Guid.Empty);
        var provider = new DueCheckProvider(context, new FixedTimeProvider(_now));

        await provider.ClaimAsync(loaded, _now.AddSeconds(60), CancellationToken.None);

        // This is the property that stops a slow probe being launched once a second: after the
        // claim, the same tick's query must not return it again.
        var stillDue = await provider.GetDueAsync(CancellationToken.None);

        Assert.DoesNotContain(stillDue, s => s.CheckId == loaded.CheckId);
    }

    [Fact]
    public async Task ASuspendedAccountStopsProbingTheCustomersSite()
    {
        // Suspension was paper. Nothing in the scheduling path read Tenant.IsActive, so an account the
        // administrator had shut off went on hitting somebody's website at its interval for ever - and
        // went on emailing the suspended account's users about it. Sending unsolicited traffic to a
        // third party after deciding to stop serving them is the worst thing on this list, because the
        // harm lands on somebody who is not even our customer.
        var checkId = await SeedAsync(dueAt: _now);

        using (var context = fixture.ContextFor(_tenant))
        {
            (await context.Tenants.SingleAsync(t => t.Id == _tenant)).IsActive = false;
            await context.SaveChangesAsync();
        }

        using var reader = fixture.ContextFor(Guid.Empty);
        var due = await new DueCheckProvider(reader, new FixedTimeProvider(_now)).GetDueAsync(CancellationToken.None);

        Assert.DoesNotContain(due, s => s.CheckId == checkId);
    }

    private async Task<CheckSchedule> LoadThroughOneContextAsync()
    {
        using var context = fixture.ContextFor(Guid.Empty);

        return (await new DueCheckProvider(context, new FixedTimeProvider(_now))
            .GetDueAsync(CancellationToken.None))
            .Single(s => s.TenantId == _tenant);
    }

    private async Task<Guid> SeedAsync(DateTimeOffset dueAt)
    {
        using var context = fixture.ContextFor(_tenant);

        // The account itself, because the scheduler now asks whether it is still active.
        context.Tenants.Add(new Tenant
        {
            Id = _tenant,
            Name = $"account-{_tenant:N}",
            Plan = PlanTier.Free,
            IsActive = true,
            CreatedAt = _now.AddDays(-1),
        });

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
            CreatedAt = _now,
        };

        context.Checks.Add(check);
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = check.Id,
            NextRunAt = dueAt,
            LatestStatus = CheckStatus.Pending,
        });
        await context.SaveChangesAsync();

        return check.Id;
    }
}
