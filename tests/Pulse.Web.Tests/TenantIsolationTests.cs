using Microsoft.EntityFrameworkCore;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class TenantIsolationTests(PostgresFixture fixture)
{
    private readonly Guid _tenantA = Guid.NewGuid();
    private readonly Guid _tenantB = Guid.NewGuid();

    [Fact]
    public async Task ReadsAreScopedToTheResolvedTenant()
    {
        await SeedSiteAsync(_tenantA, "a-site");
        await SeedSiteAsync(_tenantB, "b-site");

        using var context = fixture.ContextFor(_tenantA);
        var sites = await context.Sites.ToListAsync();

        Assert.Equal("a-site", Assert.Single(sites).Name);
    }

    [Fact]
    public async Task DirectAccessByIdAcrossTenantsReturnsNothing()
    {
        var otherTenantsSiteId = await SeedSiteAsync(_tenantB, "b-site");

        using var context = fixture.ContextFor(_tenantA);

        Assert.Null(await context.Sites.FirstOrDefaultAsync(s => s.Id == otherTenantsSiteId));
    }

    [Fact]
    public async Task HistoryDoesNotLeakAcrossTenants()
    {
        var ownCheckId = await SeedHistoryAsync(_tenantA, "a-site");
        await SeedHistoryAsync(_tenantB, "b-site");

        using var context = fixture.ContextFor(_tenantA);
        var results = await context.CheckResults.ToListAsync();

        Assert.Equal(ownCheckId, Assert.Single(results).CheckId);
    }

    [Fact]
    public async Task TenantIdIsStampedAutomaticallyOnInsert()
    {
        var siteId = await SeedSiteAsync(_tenantA, "a-site");

        using var context = fixture.ContextFor(Guid.Empty);
        var stored = await context.Sites.IgnoreQueryFilters().SingleAsync(s => s.Id == siteId);

        Assert.Equal(_tenantA, stored.TenantId);
    }

    [Fact]
    public async Task AClientCannotChooseItsOwnTenant()
    {
        var site = new Site
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantB,
            Name = "a-site",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        using (var writer = fixture.ContextFor(_tenantA))
        {
            writer.Sites.Add(site);
            await writer.SaveChangesAsync();
        }

        using var reader = fixture.ContextFor(Guid.Empty);
        var stored = await reader.Sites.IgnoreQueryFilters().SingleAsync(s => s.Id == site.Id);

        Assert.Equal(_tenantA, stored.TenantId);
    }

    [Fact]
    public async Task AnUnresolvedTenantSeesNothing()
    {
        await SeedSiteAsync(_tenantA, "a-site");

        using var context = fixture.ContextFor(Guid.Empty);

        Assert.Empty(await context.Sites.ToListAsync());
    }

    [Fact]
    public async Task IgnoreQueryFiltersIsTheExplicitBackgroundEscapeHatch()
    {
        await SeedSiteAsync(_tenantA, "a-site");
        await SeedSiteAsync(_tenantB, "b-site");

        using var context = fixture.ContextFor(Guid.Empty);
        var tenantIds = await context.Sites.IgnoreQueryFilters().Select(s => s.TenantId).ToListAsync();

        Assert.Contains(_tenantA, tenantIds);
        Assert.Contains(_tenantB, tenantIds);
    }

    private async Task<Guid> SeedSiteAsync(Guid tenantId, string name)
    {
        using var context = fixture.ContextFor(tenantId);
        var site = new Site
        {
            Id = Guid.NewGuid(),
            Name = name,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        context.Sites.Add(site);
        await context.SaveChangesAsync();

        return site.Id;
    }

    private async Task<Guid> SeedHistoryAsync(Guid tenantId, string name)
    {
        using var context = fixture.ContextFor(tenantId);
        var check = new Check
        {
            Id = Guid.NewGuid(),
            Site = new Site
            {
                Id = Guid.NewGuid(),
                Name = name,
                CreatedAt = DateTimeOffset.UtcNow,
            },
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = "example.test",
            Path = "/",
            IntervalSeconds = 60,
            TimeoutMs = 5000,
            RetryDelaySeconds = 10,
            FailureThreshold = 1,
            IsEnabled = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        context.Checks.Add(check);
        context.CheckResults.Add(new CheckResult
        {
            CheckId = check.Id,
            ScheduledFor = DateTimeOffset.UtcNow,
            CheckedAt = DateTimeOffset.UtcNow,
            Status = CheckStatus.Up,
            ResponseMs = 12,
            StatusCode = 200,
        });
        await context.SaveChangesAsync();

        return check.Id;
    }
}
