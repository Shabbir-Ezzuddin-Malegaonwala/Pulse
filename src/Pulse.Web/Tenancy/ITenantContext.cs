namespace Pulse.Web.Tenancy;

public interface ITenantContext
{
    Guid TenantId { get; }
}
