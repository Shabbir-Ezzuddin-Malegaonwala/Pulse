namespace Pulse.Web.Management;

public interface ICheckService
{
    Task<CheckFormViewModel?> ExistingAsync(Guid checkId, CancellationToken cancellationToken);

    Task<CheckDetailViewModel?> DetailAsync(Guid checkId, CancellationToken cancellationToken);

    Task<SaveResult> CreateAsync(Guid siteId, CheckFormViewModel form, CancellationToken cancellationToken);

    Task<SaveResult> UpdateAsync(Guid checkId, CheckFormViewModel form, CancellationToken cancellationToken);

    Task<Guid?> SetEnabledAsync(Guid checkId, bool isEnabled, CancellationToken cancellationToken);

    Task<Guid?> DeleteAsync(Guid checkId, CancellationToken cancellationToken);
}
