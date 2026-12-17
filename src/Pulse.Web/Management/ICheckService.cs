using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public interface ICheckService
{
    // The signed-in tenant's plan, so a form can state the limits it will be judged by.
    Task<PlanTier> PlanAsync(CancellationToken cancellationToken);

    // How many checks this account already has, so a form can say what is left before it refuses.
    Task<int> CountAsync(CancellationToken cancellationToken);

    Task<CheckFormViewModel?> ExistingAsync(Guid checkId, CancellationToken cancellationToken);

    Task<CheckDetailViewModel?> DetailAsync(Guid checkId, CancellationToken cancellationToken);

    Task<SaveResult> CreateAsync(Guid siteId, CheckFormViewModel form, CancellationToken cancellationToken);

    Task<SaveResult> UpdateAsync(Guid checkId, CheckFormViewModel form, CancellationToken cancellationToken);

    Task<Guid?> SetEnabledAsync(Guid checkId, bool isEnabled, CancellationToken cancellationToken);

    Task<Guid?> DeleteAsync(Guid checkId, CancellationToken cancellationToken);
}
