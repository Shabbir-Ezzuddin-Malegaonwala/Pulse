using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public sealed class SiteService(ApplicationDbContext context, TimeProvider timeProvider) : ISiteService
{
    // Matches CheckService: large enough that an ordinary delete is one or two round trips,
    // small enough that the transaction behind each one stays ordinary.
    private const int _deleteBatch = 10_000;

    public async Task<IReadOnlyList<SiteRowViewModel>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await context.Sites
            .OrderBy(s => s.Name)
            .Select(s => new
            {
                s.Id,
                s.Name,
                Checks = context.Checks
                    .Where(c => c.SiteId == s.Id)
                    .OrderBy(c => c.CreatedAt)
                    .Select(c => new
                    {
                        c.Id,
                        c.Kind,
                        c.Host,
                        c.Path,
                        c.Port,
                        c.IsEnabled,
                        c.CreatedAt,
                        Schedule = context.CheckSchedules
                            .Where(x => x.CheckId == c.Id)
                            .Select(x => new { x.LatestStatus, x.LastRunAt })
                            .FirstOrDefault(),
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();

        return
        [
            .. rows.Select(s =>
            {
                var checks = s.Checks
                    .Select(c => new
                    {
                        Row = new CheckRowViewModel(
                            c.Id,
                            Wording.CheckName(c.Kind, c.Host, c.Path, c.Port),
                            c.Schedule is null ? CheckStatus.Pending : c.Schedule.LatestStatus,
                            c.IsEnabled),
                        EnteredStateAt = c.Schedule?.LastRunAt ?? c.CreatedAt,
                    })
                    .ToList();

                var snapshots = checks
                    .Select(c => new CheckSnapshot(
                        c.Row.Id,
                        s.Id,
                        s.Name,
                        c.Row.Target,
                        c.Row.Status,
                        c.Row.IsEnabled,
                        Wording.Outcome(c.Row.Status, null, null, null),
                        c.EnteredStateAt))
                    .ToList();

                return new SiteRowViewModel(
                    s.Id,
                    s.Name,
                    checks.Count,
                    Rollup.ForSite(s.Id, s.Name, snapshots, now).Status,
                    [.. checks.Select(c => c.Row)]);
            })
        ];
    }

    public Task<string?> NameAsync(Guid id, CancellationToken cancellationToken) =>
        context.Sites.Where(s => s.Id == id).Select(s => s.Name).FirstOrDefaultAsync(cancellationToken);

    public async Task<SaveResult> CreateAsync(string name, CancellationToken cancellationToken)
    {
        context.Sites.Add(new Site { Id = Guid.NewGuid(), Name = name.Trim(), CreatedAt = timeProvider.GetUtcNow() });

        return await SaveAsync(cancellationToken);
    }

    public async Task<SaveResult> RenameAsync(Guid id, string name, CancellationToken cancellationToken)
    {
        var site = await context.Sites.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (site is null)
        {
            return SaveResult.Failed(string.Empty, "That entry no longer exists.");
        }

        site.Name = name.Trim();

        return await SaveAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var site = await context.Sites.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (site is null)
        {
            return false;
        }

        // The history of every check under this site comes away first, deepest last. The CheckResult
        // foreign key restricts rather than cascades - deliberately, so that no delete can quietly
        // turn into a hundred million rows - and a bare Remove here therefore threw, which made any
        // site that had ever been measured impossible to delete.
        var checkIds = await context.Checks
            .Where(c => c.SiteId == id)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        if (checkIds.Count > 0)
        {
            int removed;

            do
            {
                removed = await context.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    DELETE FROM "CheckResult"
                    WHERE ctid IN (
                        SELECT ctid FROM "CheckResult" WHERE "CheckId" = ANY({checkIds}) LIMIT {_deleteBatch}
                    )
                    """,
                    cancellationToken);
            }
            while (removed == _deleteBatch);

            await context.Incidents.Where(i => checkIds.Contains(i.CheckId)).ExecuteDeleteAsync(cancellationToken);
            await context.CheckSchedules.Where(s => checkIds.Contains(s.CheckId)).ExecuteDeleteAsync(cancellationToken);
            await context.Checks.Where(c => checkIds.Contains(c.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        context.Sites.Remove(site);
        await context.SaveChangesAsync(cancellationToken);

        return true;
    }

    private async Task<SaveResult> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return SaveResult.Ok;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return SaveResult.Failed(nameof(SiteFormViewModel.Name), "You already have an entry with that name.");
        }
    }
}
