using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pulse.Web.Domain;

namespace Pulse.Web.Data;

public sealed class TenantStampingInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Stamp(DbContext? context)
    {
        if (context is not ApplicationDbContext applicationContext)
        {
            return;
        }

        foreach (var entry in applicationContext.ChangeTracker.Entries<ITenantScoped>())
        {
            if (entry.State != EntityState.Added)
            {
                continue;
            }

            if (applicationContext.CurrentTenantId == Guid.Empty)
            {
                throw new InvalidOperationException(
                    $"Cannot save {entry.Entity.GetType().Name}: no tenant is resolved on this DbContext.");
            }

            entry.Entity.TenantId = applicationContext.CurrentTenantId;
        }
    }
}
