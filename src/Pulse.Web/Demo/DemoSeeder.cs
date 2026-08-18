using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Data;
using Pulse.Web.Domain;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Demo;

public sealed class DemoSeeder(IServiceScopeFactory scopeFactory, IServer server, TimeProvider timeProvider) : IHostedService
{
    private const int _fallbackPort = 5080;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        await using var context = new ApplicationDbContext(
            scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>(),
            new MutableTenantContext { TenantId = DemoData.TenantId });

        await context.Database.MigrateAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();

        if (!await context.Tenants.AnyAsync(t => t.Id == DemoData.TenantId, cancellationToken))
        {
            context.Tenants.Add(DemoData.Tenant(now));
        }

        // The demo account is what the landing page shows, so it is reconciled to its definition on every
        // start rather than only filled in once.
        context.Sites.RemoveRange(await context.Sites
            .Where(s => !DemoData.SiteIds.Contains(s.Id))
            .ToListAsync(cancellationToken));

        foreach (var definition in DemoData.Sites)
        {
            var site = await context.Sites.FirstOrDefaultAsync(s => s.Id == definition.Id, cancellationToken);

            if (site is null)
            {
                context.Sites.Add(new Site { Id = definition.Id, Name = definition.Name, CreatedAt = now });
            }
            else
            {
                site.Name = definition.Name;
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        context.Checks.RemoveRange(await context.Checks
            .Where(c => !DemoData.CheckIds.Contains(c.Id))
            .ToListAsync(cancellationToken));

        var port = LocalPort();

        for (var index = 0; index < DemoData.Checks.Count; index++)
        {
            var definition = DemoData.Checks[index];
            var check = await context.Checks.FirstOrDefaultAsync(c => c.Id == definition.Id, cancellationToken);

            if (check is null)
            {
                check = new Check { Id = definition.Id, Host = definition.Host ?? "localhost", CreatedAt = now.AddDays(-30) };

                context.Checks.Add(check);
                context.CheckSchedules.Add(new CheckSchedule
                {
                    CheckId = definition.Id,
                    NextRunAt = now,
                    LastRunAt = now.AddHours(-1),
                    LastSuccessAt = now.AddHours(-1),
                    LatestStatus = AddHistory(context, definition, index, now),
                    ConsecutiveFailures = 0,
                });
            }

            var isLocal = definition.Host is null;

            check.SiteId = definition.SiteId;
            check.Host = definition.Host ?? "localhost";
            check.Kind = definition.Kind;
            check.Scheme = definition.Kind == CheckKind.Http ? (isLocal ? CheckScheme.Http : CheckScheme.Https) : null;
            check.Path = definition.Kind == CheckKind.Http ? definition.Path : null;
            check.Port = definition.Kind == CheckKind.Tcp ? definition.Port : isLocal ? port : null;
            check.IntervalSeconds = DemoData.IntervalSeconds;
            check.TimeoutMs = DemoData.TimeoutMs;
            check.RetryDelaySeconds = DemoData.RetryDelaySeconds;
            check.FailureThreshold = DemoData.FailureThreshold;
            check.DegradedMs = definition.DegradedMs;
            check.ExpectContent = definition.ExpectContent;
            check.IsEnabled = true;
            check.IsPublic = true;
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static CheckStatus AddHistory(ApplicationDbContext context, DemoCheck definition, int index, DateTimeOffset now)
    {
        var failing = FailingHours(index);
        var latest = CheckStatus.Up;
        var outageStartedAt = default(DateTimeOffset?);
        var outageLength = 0;

        for (var hoursAgo = DemoData.HistoryHours; hoursAgo >= 1; hoursAgo--)
        {
            var at = now.AddHours(-hoursAgo);
            var down = failing.Contains(hoursAgo);
            var responseMs = definition.DegradedMs is null ? 90 + (hoursAgo % 60) : 2200 + (hoursAgo % 400);

            latest = down
                ? CheckStatus.Down
                : definition.DegradedMs is int degraded && responseMs > degraded
                    ? CheckStatus.Degraded
                    : CheckStatus.Up;

            context.CheckResults.Add(new CheckResult
            {
                CheckId = definition.Id,
                ScheduledFor = at,
                CheckedAt = at,
                Status = latest,
                ResponseMs = down ? null : responseMs,
                StatusCode = down ? 502 : 200,
                ErrorKind = down ? ErrorKind.Http : null,
                ErrorDetail = down ? "BadGateway" : null,
                ObservedFrom = DemoData.SeedOrigin,
            });

            if (down)
            {
                outageStartedAt ??= at;
                outageLength++;
                continue;
            }

            if (outageLength >= DemoData.FailureThreshold && outageStartedAt is DateTimeOffset startedAt)
            {
                var confirmedAt = startedAt.AddHours(DemoData.FailureThreshold - 1);

                context.Incidents.Add(new Incident
                {
                    Id = Guid.NewGuid(),
                    CheckId = definition.Id,
                    StartedAt = startedAt,
                    ConfirmedAt = confirmedAt,
                    ResolvedAt = at,
                    ResolutionReason = ResolutionReason.Recovered,
                    LastErrorKind = ErrorKind.Http,
                    NotifiedAt = confirmedAt,
                });
            }

            outageStartedAt = null;
            outageLength = 0;
        }

        return latest;
    }

    // Isolated single failures teach the confirmation rule; the run of four is the outage that opened one.
    private static HashSet<int> FailingHours(int index) => [3 + index, 27 + index, .. Enumerable.Range(96 + index, 4)];

    private int LocalPort()
    {
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];

        foreach (var address in addresses)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp)
            {
                return uri.Port;
            }
        }

        return _fallbackPort;
    }
}
