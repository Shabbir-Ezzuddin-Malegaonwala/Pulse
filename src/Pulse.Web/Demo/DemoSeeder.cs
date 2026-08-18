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

        foreach (var site in DemoData.Sites.Where(s => !context.Sites.Any(existing => existing.Id == s.Id)))
        {
            context.Sites.Add(new Site { Id = site.Id, Name = site.Name, CreatedAt = now });
        }

        await context.SaveChangesAsync(cancellationToken);

        var port = LocalPort();

        for (var index = 0; index < DemoData.Checks.Count; index++)
        {
            var definition = DemoData.Checks[index];

            if (await context.Checks.AnyAsync(c => c.Id == definition.Id, cancellationToken))
            {
                continue;
            }

            context.Checks.Add(new Check
            {
                Id = definition.Id,
                SiteId = definition.SiteId,
                Kind = CheckKind.Http,
                Scheme = CheckScheme.Http,
                Host = "localhost",
                Path = definition.Path,
                Port = port,
                IntervalSeconds = DemoData.IntervalSeconds,
                TimeoutMs = DemoData.TimeoutMs,
                RetryDelaySeconds = DemoData.RetryDelaySeconds,
                FailureThreshold = DemoData.FailureThreshold,
                DegradedMs = definition.DegradedMs,
                ExpectContent = definition.ExpectContent,
                IsEnabled = true,
                IsPublic = true,
                CreatedAt = now.AddDays(-30),
            });

            var latest = AddHistory(context, definition, index, now);

            context.CheckSchedules.Add(new CheckSchedule
            {
                CheckId = definition.Id,
                NextRunAt = now,
                LastRunAt = now.AddHours(-1),
                LastSuccessAt = now.AddHours(-1),
                LatestStatus = latest,
                ConsecutiveFailures = 0,
            });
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
