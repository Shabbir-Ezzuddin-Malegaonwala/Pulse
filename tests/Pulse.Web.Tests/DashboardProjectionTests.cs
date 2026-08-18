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
        var failure = dashboard.RecentObservations.First(o => o.What == "HTTP 502");

        Assert.Equal("Confirmation threshold not met", failure.WhyNoIncident);
        Assert.All(dashboard.RecentObservations.Where(o => o.What != "HTTP 502"), o => Assert.Null(o.WhyNoIncident));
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

        Assert.All(dashboard.RecentObservations, o => Assert.Null(o.WhyNoIncident));
        Assert.Equal("Ongoing: HTTP error", Assert.Single(dashboard.RecentIncidents).What);
    }

    [Fact]
    public async Task OnlyLiveObservationsSinceStartupAreCountedAndSeededHistoryIsDisclosed()
    {
        var checkId = await SeedAsync("green", CheckStatus.Up);

        using (var context = fixture.ContextFor(_tenant))
        {
            context.CheckResults.Add(Result(checkId, CheckStatus.Up, _now.AddDays(-2), DemoData.SeedOrigin));
            context.CheckResults.Add(Result(checkId, CheckStatus.Up, _now.AddMinutes(-30), DemoData.LiveOrigin));
            await context.SaveChangesAsync();
        }

        var dashboard = await ProjectAsync();

        Assert.Equal(1, dashboard.Monitoring.ChecksCompletedSinceStartup);
        Assert.Equal(_now.AddMinutes(-5), dashboard.SeededBefore!.Value, TimeSpan.FromSeconds(1));
        Assert.False(dashboard.Monitoring.IsRunning);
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
                RetryDelaySeconds = 30,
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
        ResponseMs = status is CheckStatus.Down ? null : 42,
        StatusCode = status is CheckStatus.Down ? 502 : 200,
        ErrorKind = status is CheckStatus.Down ? ErrorKind.Http : null,
        ObservedFrom = observedFrom,
    };
}
