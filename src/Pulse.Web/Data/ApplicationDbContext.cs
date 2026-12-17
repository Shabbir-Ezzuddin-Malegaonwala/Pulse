using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Administration;
using Pulse.Web.Domain;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    // Read live, never snapshotted: the identity cookie handler resolves this context while validating
    // the security stamp, which is before HttpContext.User carries the tenant claim.
    public Guid CurrentTenantId => tenantContext.TenantId;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Check> Checks => Set<Check>();
    public DbSet<CheckSchedule> CheckSchedules => Set<CheckSchedule>();
    public DbSet<CheckResult> CheckResults => Set<CheckResult>();
    public DbSet<Incident> Incidents => Set<Incident>();

    // Not account-scoped, deliberately: it belongs to the platform and must outlive the account it
    // refers to. An audit row that vanishes with its subject records nothing.
    public DbSet<AdminAction> AdminActions => Set<AdminAction>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddInterceptors(new TenantStampingInterceptor());
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        var currentTenantId = Expression.Property(Expression.Constant(this), nameof(CurrentTenantId));

        foreach (var entityType in builder.Model.GetEntityTypes().ToList())
        {
            if (entityType.BaseType is not null || !typeof(ITenantScoped).IsAssignableFrom(entityType.ClrType))
            {
                continue;
            }

            var entity = Expression.Parameter(entityType.ClrType, "e");
            var comparison = Expression.Equal(
                Expression.Property(entity, nameof(ITenantScoped.TenantId)),
                currentTenantId);

            builder.Entity(entityType.ClrType).HasQueryFilter(Expression.Lambda(comparison, entity));
        }
    }
}
