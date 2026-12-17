using Microsoft.EntityFrameworkCore;
using Pulse.Web.Dashboard;
using Pulse.Web.Demo;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class DashboardProjectionTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    private readonly Guid _tenant = Guid.NewGuid();

    [Fact]
    public async Task ASiteWhoseChecksAreAllUpIsHealthyAndTheOtherIsAffected()
    {
        await SeedAsync("green", CheckStatus.Up, CheckStatus.Up);
        await SeedAsync("red", CheckStatus.Up, CheckStatus.Down);

        var dashboard = await ProjectAsync();

        Assert.Equal("green", Assert.Single(dashboard.HealthySites).Name);
        var affected = Assert.Single(dashboard.AffectedSites);
        Assert.Equal("red", affected.Name);
        Assert.Equal(CheckStatus.Down, affected.Status);
        Assert.Equal(1, affected.HealthyCount);
        Assert.Equal(2, affected.TotalCount);
        Assert.Equal("1 site down", dashboard.Availability.Headline);
    }

    [Fact]
    public async Task TheCauseNamesTheChildCheckAndItsError()
    {
        await SeedAsync("red", CheckStatus.Up, CheckStatus.Down);

        var dashboard = await ProjectAsync();
        var cause = Assert.Single(dashboard.AffectedSites).Cause;

        Assert.NotNull(cause);
        Assert.EndsWith("/1", cause.CheckName, StringComparison.Ordinal);
        Assert.Equal("HTTP 502", cause.Detail);
    }

    [Fact]
    public async Task AFailureWithNoIncidentIsReportedWithItsReason()
    {
        await SeedAsync("red", CheckStatus.Down);

        var dashboard = await ProjectAsync();
        var failure = dashboard.RecentObservations.All.First(o => o.What == "HTTP 502");

        Assert.Equal("Confirmation threshold not met", failure.WhyNoIncident);
        Assert.All(dashboard.RecentObservations.All.Where(o => o.What != "HTTP 502"), o => Assert.Null(o.WhyNoIncident));

        // The row is the only thing on the dashboard that explains why a failure did not raise an
        // incident, so it has to be one of the rows a reader sees without opening anything.
        Assert.Contains(failure, dashboard.RecentObservations.Shown);
    }

    [Fact]
    public async Task AFailureCoveredByAnIncidentCarriesNoReason()
    {
        var checkId = await SeedAsync("red", CheckStatus.Down);

        using (var context = fixture.ContextFor(_tenant))
        {
            context.Incidents.Add(new Incident
            {
                Id = Guid.NewGuid(),
                CheckId = checkId,
                StartedAt = _now.AddMinutes(-10),
                ConfirmedAt = _now.AddMinutes(-9),
                LastErrorKind = ErrorKind.Http,
            });
            await context.SaveChangesAsync();
        }

        var dashboard = await ProjectAsync();

        Assert.All(dashboard.RecentObservations.All, o => Assert.Null(o.WhyNoIncident));
        Assert.Equal("Ongoing: HTTP error", Assert.Single(dashboard.RecentIncidents.All).What);
    }

    [Fact]
    public async Task AnIncidentOnTheDashboardCanBeOpened()
    {
        // The row carries its incident's id so it can lead to the page that explains it. Without the
        // id it was text: a person could see that something had broken and had nowhere to click.
        await SeedAsync("red", CheckStatus.Down);

        using (var context = fixture.ContextFor(_tenant))
        {
            var checkId = await context.Checks.Select(c => c.Id).FirstAsync();

            context.Incidents.Add(new Incident
            {
                Id = Guid.NewGuid(),
                CheckId = checkId,
                StartedAt = _now.AddHours(-1),
                ConfirmedAt = _now.AddHours(-1),
                LastErrorKind = ErrorKind.Http,
            });
            await context.SaveChangesAsync();
        }

        var dashboard = await ProjectAsync();
        var row = Assert.Single(dashboard.RecentIncidents.All);

        Assert.NotEqual(Guid.Empty, row.Id);
    }

    [Fact]
    public async Task AStateOlderThanTheWindowSaysSoRatherThanGuessing()
    {
        // The walk that finds when a check entered its state reads a fixed number of observations. A
        // state older than that ran off the end and the board printed the window's edge as the start,
        // so a five-day outage was announced as two hours. Saying nothing beats a confident wrong
        // number, and the incident page knows the real answer.
        var checkId = await SeedAsync("red", CheckStatus.Down);

        using (var context = fixture.ContextFor(_tenant))
        {
            // More failures than the walk can see, all the same state.
            for (var minute = 1; minute <= 130; minute++)
            {
                // Offset a second, because the seed helper already wrote a row on the five-minute mark.
                context.CheckResults.Add(Result(checkId, CheckStatus.Down, _now.AddMinutes(-minute).AddSeconds(-1), DemoData.LiveOrigin));
            }

            await context.SaveChangesAsync();
        }

        var dashboard = await ProjectAsync();
        var cause = Assert.Single(dashboard.AffectedSites).Cause;

        Assert.NotNull(cause);
        Assert.Null(cause.Duration);
    }

    [Fact]
    public async Task OnlyChecksThatHaveReportedSinceStartupAreCounted()
    {
        // Two checks, one of which last ran before the monitor started. The tile answers "is my
        // monitoring alive", so a check that has not spoken since start-up must not be counted.
        await SeedAsync("green", CheckStatus.Up, CheckStatus.Up);

        using (var context = fixture.ContextFor(_tenant))
        {
            var schedules = await context.CheckSchedules.OrderBy(s => s.CheckId).ToListAsync();

            schedules[0].LastRunAt = _now.AddMinutes(-30);
            schedules[1].LastRunAt = _now.AddDays(-2);
            await context.SaveChangesAsync();
        }

        var dashboard = await ProjectAsync();

        Assert.Equal(1, dashboard.Monitoring.ChecksReportingSinceStartup);
        Assert.False(dashboard.Monitoring.IsRunning);
    }

    [Fact]
    public async Task SeededHistoryIsDisclosedOnTheOneAccountThatHasIt()
    {
        // Only the demo seeder writes seeded rows, and only into the demo account. Asking every other
        // tenant's whole history whether any of it was seeded was a full scan to learn nothing.
        using (var context = fixture.ContextFor(DemoData.TenantId))
        {
            if (!await context.Tenants.AnyAsync(t => t.Id == DemoData.TenantId))
            {
                context.Tenants.Add(new Tenant
                {
                    Id = DemoData.TenantId,
                    Name = "Demo",
                    Plan = PlanTier.Professional,
                    IsActive = true,
                    CreatedAt = _now.AddYears(-1),
                });
            }

            var site = new Site { Id = Guid.NewGuid(), Name = $"demo-{Guid.NewGuid()}", CreatedAt = _now };
            var check = new Check
            {
                Id = Guid.NewGuid(),
                SiteId = site.Id,
                Kind = CheckKind.Http,
                Scheme = CheckScheme.Https,
                Host = "demo.example",
                Path = "/",
                IntervalSeconds = 60,
                TimeoutMs = 5000,
                FailureThreshold = 2,
                IsEnabled = true,
                CreatedAt = _now.AddDays(-1),
            };

            context.Sites.Add(site);
            context.Checks.Add(check);
            context.CheckSchedules.Add(new CheckSchedule
            {
                CheckId = check.Id,
                NextRunAt = _now.AddMinutes(1),
                LatestStatus = CheckStatus.Up,
            });
            context.CheckResults.Add(Result(check.Id, CheckStatus.Up, _now.AddMinutes(-5), DemoData.SeedOrigin));
            await context.SaveChangesAsync();
        }

        var dashboard = await new DashboardProjection(
            fixture.Options,
            new MonitoringHeartbeat(new FixedTimeProvider(_now.AddHours(-1))),
            new FixedTimeProvider(_now)).ForTenantAsync(DemoData.TenantId, CancellationToken.None);

        Assert.NotNull(dashboard.SeededBefore);
    }

    [Fact]
    public async Task AnOlderUnconfirmedFailureStaysOnScreenAfterNewerRowsWouldHaveBuriedIt()
    {
        var checkId = await SeedAsync("red", CheckStatus.Down);

        // Six healthy observations, all newer than the failure, so a plain "newest four" cut would
        // hide the only row that explains why no incident was raised.
        using (var context = fixture.ContextFor(_tenant))
        {
            for (var slot = 1; slot <= 6; slot++)
            {
                context.CheckResults.Add(Result(checkId, CheckStatus.Up, _now.AddSeconds(-slot * 10), DemoData.SeedOrigin));
            }

            await context.SaveChangesAsync();
        }

        var dashboard = await ProjectAsync();

        Assert.Contains(dashboard.RecentObservations.Shown, o => o.WhyNoIncident is not null);
        Assert.DoesNotContain(dashboard.RecentObservations.Rest, o => o.WhyNoIncident is not null);
    }

    private Task<DashboardViewModel> ProjectAsync() =>
        new DashboardProjection(
            fixture.Options,
            new MonitoringHeartbeat(new FixedTimeProvider(_now.AddHours(-1))),
            new FixedTimeProvider(_now)).ForTenantAsync(_tenant, CancellationToken.None);

    private async Task<Guid> SeedAsync(string siteName, params CheckStatus[] statuses)
    {
        using var context = fixture.ContextFor(_tenant);
        var site = new Site { Id = Guid.NewGuid(), Name = siteName, CreatedAt = _now };
        context.Sites.Add(site);

        var lastCheckId = Guid.Empty;

        for (var index = 0; index < statuses.Length; index++)
        {
            var check = new Check
            {
                Id = Guid.NewGuid(),
                SiteId = site.Id,
                Kind = CheckKind.Http,
                Scheme = CheckScheme.Https,
                Host = "example.test",
                Path = $"/{index}",
                IntervalSeconds = 60,
                TimeoutMs = 5000,
                FailureThreshold = 2,
                IsEnabled = true,
                CreatedAt = _now,
            };

            context.Checks.Add(check);
            context.CheckSchedules.Add(new CheckSchedule
            {
                CheckId = check.Id,
                NextRunAt = _now.AddMinutes(1),
                LatestStatus = statuses[index],
            });
            context.CheckResults.Add(Result(check.Id, statuses[index], _now.AddMinutes(-5), DemoData.SeedOrigin));
            lastCheckId = check.Id;
        }

        await context.SaveChangesAsync();

        return lastCheckId;
    }

    private static CheckResult Result(Guid checkId, CheckStatus status, DateTimeOffset at, string observedFrom) => new()
    {
        CheckId = checkId,
        ScheduledFor = at,
        CheckedAt = at,
        Status = status,
        IntervalSeconds = 60,
        ResponseMs = status is CheckStatus.Down ? null : 42,
        StatusCode = status is CheckStatus.Down ? 502 : 200,
        ErrorKind = status is CheckStatus.Down ? ErrorKind.Http : null,
        ObservedFrom = observedFrom,
    };
}
