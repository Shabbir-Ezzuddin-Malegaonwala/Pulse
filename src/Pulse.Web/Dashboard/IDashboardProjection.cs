namespace Pulse.Web.Dashboard;

public interface IDashboardProjection
{
    Task<DashboardViewModel> ForTenantAsync(Guid tenantId, CancellationToken cancellationToken);
}
