namespace Pulse.Web.Tenancy;

public sealed class MutableTenantContext : ITenantContext
{
    public Guid TenantId { get; set; }
}
