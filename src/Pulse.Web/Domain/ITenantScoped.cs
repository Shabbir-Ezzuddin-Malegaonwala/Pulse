namespace Pulse.Web.Domain;

public interface ITenantScoped
{
    Guid TenantId { get; set; }
}
