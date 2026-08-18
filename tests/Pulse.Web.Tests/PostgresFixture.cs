using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Data;
using Pulse.Web.Tenancy;
using Testcontainers.PostgreSql;

namespace Pulse.Web.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    // IdentityDbContext sizes its key columns from IdentityOptions in the application service provider,
    // so without AddDefaultIdentity's MaxLengthForKeys the model drifts from the migration.
    private static readonly IServiceProvider _identityOptions = new ServiceCollection()
        .Configure<IdentityOptions>(options => options.Stores.MaxLengthForKeys = 128)
        .BuildServiceProvider();

    public string ConnectionString => _container.GetConnectionString();

    public DbContextOptions<ApplicationDbContext> Options =>
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_container.GetConnectionString())
            .UseApplicationServiceProvider(_identityOptions)
            .Options;

    public ApplicationDbContext ContextFor(Guid tenantId) => new(Options, new MutableTenantContext { TenantId = tenantId });

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        using var context = ContextFor(Guid.Empty);
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition(nameof(PostgresCollectionDefinition))]
public sealed class PostgresCollectionDefinition : ICollectionFixture<PostgresFixture>;
