namespace Pulse.Web.Status;

public interface IStatusPageProjection
{
    Task<StatusPageViewModel?> ForTenantAsync(Guid tenantId, CancellationToken cancellationToken);
}
