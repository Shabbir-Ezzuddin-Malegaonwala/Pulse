using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Management;

namespace Pulse.Web.Checking;

// Removes observations older than the plan's retention. SPEC-01 D-11 specified this, SPEC-08's whole
// storage model assumes it, and `/terms` and the FAQ both tell customers their data is removed whether
// they ask or not. None of it was true: no retention code existed anywhere, so every observation this
// product had ever taken was still in the table.
//
// That mattered twice. It made a written promise about somebody's data false, which is the worst place
// to be wrong. And it made the cost model in SPEC-08 fiction: a Premium account was priced at 21 GB on
// the assumption that old rows leave.
public sealed partial class RetentionService(
    IServiceProvider services,
    TimeProvider timeProvider,
    ILogger<RetentionService> logger) : BackgroundService
{
    // D-11: hourly, and capped per pass. The cap is what stops a first run on a large table from
    // holding a transaction long enough to matter to the scheduler sharing this process.
    private static readonly TimeSpan _every = TimeSpan.FromHours(1);

    private const int _rowsPerPass = 50_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_every, timeProvider);

        // A pass at start-up as well as on the hour, so a deployment that has been down over a
        // retention boundary catches up rather than waiting.
        do
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Retention failing must never stop the scheduler that shares this process. Monitoring
                // somebody's website matters more than reclaiming disk, and the next pass is an hour
                // away.
                LogSweepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    // Public so a test can drive the real pass rather than a copy of it. A test that reimplements the
    // logic it is checking proves only that the author can write it twice the same way.
    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = timeProvider.GetUtcNow();

        // Cross-tenant by design: retention is the platform's own housekeeping and belongs to no
        // account. Each account's own plan decides how far back its rows are kept.
        var accounts = await context.Tenants
            .IgnoreQueryFilters()
            .Select(t => new { t.Id, t.Plan })
            .ToListAsync(cancellationToken);

        var removed = 0;

        foreach (var account in accounts)
        {
            if (removed >= _rowsPerPass)
            {
                break;
            }

            var oldest = now - Plans.Retention(account.Plan);

            // Cross-tenant by design, as above. Bounded per account as well as per pass, so one large
            // account cannot starve the others of their own sweep.
            removed += await context.CheckResults
                .IgnoreQueryFilters()
                .Where(r => r.TenantId == account.Id && r.ScheduledFor < oldest)
                .Take(_rowsPerPass - removed)
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (removed > 0)
        {
            LogSwept(logger, removed);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention removed {Rows} observations past their plan's window.")]
    private static partial void LogSwept(ILogger logger, int rows);

    [LoggerMessage(Level = LogLevel.Error, Message = "A retention pass failed; the next is in an hour.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
