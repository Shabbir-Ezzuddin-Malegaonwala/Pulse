namespace Pulse.Web.Tenancy;

// Application code must never call IgnoreQueryFilters() unless the operation is intentionally
// cross-tenant: background scheduling, administration or migrations.
public interface ITenantContext
{
    Guid TenantId { get; }
}
