using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pulse.Web.Checking;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Management;

namespace Pulse.Web.Tests;

// `/terms` and the FAQ both tell customers that observations older than their plan's window are
// removed whether they ask or not, and SPEC-08 prices every plan on the assumption that they are.
// None of it was true: there was no retention code anywhere, so every observation this product had
// ever taken was still in the table. A written promise about somebody's data is the worst place to
// be wrong.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class RetentionTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = new(2026, 9, 11, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(PlanTier.Free, 7)]
    [InlineData(PlanTier.Professional, 90)]
    [InlineData(PlanTier.Enterprise, 395)]
    public void EachPlanKeepsWhatItsPriceSaysItKeeps(PlanTier plan, int days)
    {
        // Written twice would be written differently sooner or later, and the second copy would be
        // the one in the terms.
        Assert.Equal(TimeSpan.FromDays(days), Plans.Retention(plan));
    }

    [Fact]
    public async Task ObservationsPastThePlansWindowAreRemoved()
    {
        var (tenantId, checkId) = await SeedAsync(PlanTier.Free);

        using (var seed = fixture.ContextFor(tenantId))
        {
            // Free keeps seven days. One row inside that, one well outside it.
            seed.CheckResults.Add(Result(checkId, _now.AddDays(-2)));
            seed.CheckResults.Add(Result(checkId, _now.AddDays(-30)));
            await seed.SaveChangesAsync();
        }

        await SweepAsync();

        using var reader = fixture.ContextFor(tenantId);
        var kept = await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync();

        Assert.Single(kept);
        Assert.Equal(_now.AddDays(-2), kept[0].ScheduledFor);
    }

    [Fact]
    public async Task APaidAccountKeepsWhatAFreeOneWouldHaveLost()
    {
        // The window is the plan, not a constant. A Professional account's ninety days is most of what
        // its price is for, and sweeping it on the free window would quietly delete what it paid for.
        var (tenantId, checkId) = await SeedAsync(PlanTier.Professional);

        using (var seed = fixture.ContextFor(tenantId))
        {
            seed.CheckResults.Add(Result(checkId, _now.AddDays(-30)));
            await seed.SaveChangesAsync();
        }

        await SweepAsync();

        using var reader = fixture.ContextFor(tenantId);

        Assert.Single(await reader.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());
    }

    private static CheckResult Result(Guid checkId, DateTimeOffset at) => new()
    {
        CheckId = checkId,
        ScheduledFor = at,
        CheckedAt = at,
        Status = CheckStatus.Up,
        IntervalSeconds = 300,
        ResponseMs = 42,
        StatusCode = 200,
    };

    // Drives the real pass rather than a copy of it, and without waiting an hour for the timer.
    private async Task SweepAsync()
    {
        using var context = fixture.ContextFor(Guid.Empty);
        using var provider = new SingleContextProvider(context);
        using var retention = new RetentionService(provider, new FixedTimeProvider(_now), NullLogger<RetentionService>.Instance);

        await retention.SweepAsync(CancellationToken.None);
    }

    // The service resolves a context from a scope, as a hosted service must. Here the scope is one
    // context that the fixture owns.
    private sealed class SingleContextProvider(ApplicationDbContext context) : IServiceProvider, IServiceScopeFactory, IServiceScope
    {
        public IServiceProvider ServiceProvider => this;

        public object? GetService(Type serviceType) =>
            serviceType == typeof(IServiceScopeFactory) ? this
            : serviceType == typeof(ApplicationDbContext) ? context
            : null;

        public IServiceScope CreateScope() => this;

        // The context is owned by the caller, which disposes it.
        public void Dispose()
        {
        }
    }

    private async Task<(Guid TenantId, Guid CheckId)> SeedAsync(PlanTier plan)
    {
        var tenantId = Guid.NewGuid();
        var id = Guid.NewGuid();

        using var context = fixture.ContextFor(tenantId);

        context.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = $"retention-{tenantId:N}",
            Plan = plan,
            IsActive = true,
            CreatedAt = _now.AddDays(-400),
        });
        context.Checks.Add(new Check
        {
            Id = id,
            Site = new Site { Id = Guid.NewGuid(), Name = $"site-{id:N}", CreatedAt = _now.AddDays(-400) },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "retention.example",
            Path = "/",
            IntervalSeconds = 300,
            TimeoutMs = 5000,
            FailureThreshold = 2,
            IsEnabled = true,
            CreatedAt = _now.AddDays(-400),
        });
        await context.SaveChangesAsync();

        return (tenantId, id);
    }
}
