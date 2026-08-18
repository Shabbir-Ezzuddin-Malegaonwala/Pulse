using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Tests;

public sealed class TenantQueryFilterCoverageTests
{
    [Fact]
    public void EveryTenantScopedEntityTypeHasAQueryFilter()
    {
        // The model is cached per context type, so it must be built with the same identity options as everywhere else.
        var identityOptions = new ServiceCollection()
            .Configure<IdentityOptions>(o => o.Stores.MaxLengthForKeys = 128)
            .BuildServiceProvider();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=model-only")
            .UseApplicationServiceProvider(identityOptions)
            .Options;

        using var context = new ApplicationDbContext(options, new MutableTenantContext { TenantId = Guid.NewGuid() });

        var unfiltered = context.Model.GetEntityTypes()
            .Where(e => e.BaseType is null && typeof(ITenantScoped).IsAssignableFrom(e.ClrType))
            .Where(e => e.GetDeclaredQueryFilters().Count == 0)
            .Select(e => e.ClrType.Name)
            .ToList();

        Assert.True(
            unfiltered.Count == 0,
            $"Tenant-scoped entity types with no query filter: {string.Join(", ", unfiltered)}");
    }
}
