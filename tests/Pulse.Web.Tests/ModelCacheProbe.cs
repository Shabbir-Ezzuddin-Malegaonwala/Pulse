using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class ModelCacheProbe(PostgresFixture fixture)
{
    [Fact]
    public async Task FilterIsNotBakedToTheContextThatBuiltTheModel()
    {
        var identityOptions = new ServiceCollection()
            .Configure<IdentityOptions>(o => o.Stores.MaxLengthForKeys = 128)
            .BuildServiceProvider();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .UseApplicationServiceProvider(identityOptions)
            .Options;

        var alpha = Guid.NewGuid();
        var beta = Guid.NewGuid();

        await using (var seed = new ApplicationDbContext(options, new MutableTenantContext { TenantId = alpha }))
        {
            seed.Sites.Add(new Site { Name = "alpha-site", CreatedAt = DateTimeOffset.UtcNow });
            await seed.SaveChangesAsync();
        }

        await using (var seed = new ApplicationDbContext(options, new MutableTenantContext { TenantId = beta }))
        {
            seed.Sites.Add(new Site { Name = "beta-site", CreatedAt = DateTimeOffset.UtcNow });
            await seed.SaveChangesAsync();
        }

        await using var first = new ApplicationDbContext(options, new MutableTenantContext { TenantId = alpha });
        var seenByAlpha = await first.Sites.Select(s => s.Name).ToListAsync();

        await using var second = new ApplicationDbContext(options, new MutableTenantContext { TenantId = beta });
        var seenByBeta = await second.Sites.Select(s => s.Name).ToListAsync();

        Assert.Equal(["alpha-site"], seenByAlpha);
        Assert.Equal(["beta-site"], seenByBeta);
        Assert.Same(first.Model, second.Model);
    }
}
