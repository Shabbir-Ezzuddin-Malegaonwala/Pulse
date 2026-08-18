namespace Pulse.Web.Management;

public interface ISiteService
{
    Task<IReadOnlyList<SiteRowViewModel>> ListAsync(CancellationToken cancellationToken);

    Task<string?> NameAsync(Guid id, CancellationToken cancellationToken);

    Task<SaveResult> CreateAsync(string name, CancellationToken cancellationToken);

    Task<SaveResult> RenameAsync(Guid id, string name, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
