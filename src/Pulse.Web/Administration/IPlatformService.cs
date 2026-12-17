using Pulse.Web.Domain;

namespace Pulse.Web.Administration;

public interface IPlatformService
{
    Task<PlatformOverviewViewModel> OverviewAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountRowViewModel>> AccountsAsync(string? search, CancellationToken cancellationToken);

    // Records that it was read as well as reading it. The record is for the administrator: it is what
    // answers a customer asking what was looked at and when.
    Task<AccountDetailViewModel?> AccountAsync(Guid tenantId, string administrator, CancellationToken cancellationToken);

    Task<bool> ChangePlanAsync(Guid tenantId, PlanTier plan, string reason, string administrator, CancellationToken cancellationToken);

    Task<bool> SetActiveAsync(Guid tenantId, bool isActive, string reason, string administrator, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdminActionRowViewModel>> ActivityAsync(int take, CancellationToken cancellationToken);
}
