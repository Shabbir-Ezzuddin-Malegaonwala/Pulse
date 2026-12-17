using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Status;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class StatusPageTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);
    private int _accounts;

    [Fact]
    public async Task TheDemoStatusPageIsReadableWithoutAnAccount()
    {
        using var client = _application.CreateClient();
        var path = FormattableString.Invariant($"/status/{DemoData.TenantId}");

        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(DemoData.Website.Name, body, StringComparison.Ordinal);
        Assert.Contains(DemoData.Platform.Name, body, StringComparison.Ordinal);
        Assert.Contains("of data", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Run now", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Add a site", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDemoStatusPagePublishesNoneOfOurOwnScaffolding()
    {
        using var client = _application.CreateClient();
        var path = FormattableString.Invariant($"/status/{DemoData.TenantId}");

        var body = await client.GetStringAsync(new Uri(path, UriKind.Relative));

        // A stranger reads this page as a list of a customer's real systems. Our own test endpoints
        // appearing there make the whole page read as a mock-up.
        Assert.DoesNotContain("localhost", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/demo/", body, StringComparison.Ordinal);

        // The site with the real hostname is still published, so this is not passing by publishing nothing.
        Assert.Contains(DemoData.Platform.Name, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownTenantIsNotFound()
    {
        using var client = _application.CreateClient();
        var path = FormattableString.Invariant($"/status/{Guid.NewGuid()}");

        var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OnlyPublishedTargetsAppearAndOnlyForTheirOwnTenant()
    {
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Published", email);
        await browser.AddSiteAsync("published.example");

        Guid tenantId;

        using (var lookup = fixture.ContextFor(Guid.Empty))
        {
            tenantId = await lookup.Users.Where(u => u.Email == email).Select(u => u.TenantId).SingleAsync();
        }

        using (var scoped = fixture.ContextFor(tenantId))
        {
            var siteId = await scoped.Sites.Select(s => s.Id).SingleAsync();

            await browser.AddHttpCheckAsync(siteId, "http://localhost:1/shown", 300);
            await browser.AddHttpCheckAsync(siteId, "http://localhost:1/hidden", 300);
        }

        using (var publish = fixture.ContextFor(tenantId))
        {
            foreach (var monitored in await publish.Checks.ToListAsync())
            {
                monitored.IsPublic = monitored.Path == "/shown";
            }

            await publish.SaveChangesAsync();
        }

        var path = FormattableString.Invariant($"/status/{tenantId}");
        var body = await browser.GetAsync(path);

        Assert.Contains("localhost/shown", body, StringComparison.Ordinal);
        Assert.DoesNotContain("localhost/hidden", body, StringComparison.Ordinal);
        Assert.DoesNotContain(DemoData.Website.Name, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDemoAccountReadsAsHealthyWithOneProblemBeingCaught()
    {
        using var scope = _application.Services.CreateScope();

        var page = await scope.ServiceProvider
            .GetRequiredService<IStatusPageProjection>()
            .ForTenantAsync(DemoData.TenantId, CancellationToken.None);

        Assert.NotNull(page);

        var monitors = page.Sites.SelectMany(s => s.Monitors).ToList();

        // Only the targets with a real hostname are published; the local confirmation fixture stays
        // on the demo board. Derived from the same rule the seeder applies, so this stays true if the
        // demo data changes.
        Assert.Equal(DemoData.Checks.Count(c => c.Host is not null), monitors.Count);
        Assert.True(
            monitors.Count(m => m.Status is CheckStatus.Down) <= 2,
            "The demo account exists to show a product that mostly works.");
        Assert.All(monitors, m => Assert.NotNull(m.UptimePercentage));
    }

    [Fact]
    public async Task ShorteningAChecksIntervalDoesNotRewriteTheHistoryAlreadyPublished()
    {
        // Twelve hours of history: six measured every five minutes, six every minute, exactly as a
        // real check reads after its owner tightens the interval. Reading the slot from the check's
        // CURRENT setting re-measured the older half at a fifth of its true width, so coverage fell
        // by hours the moment somebody edited a form - and the public page went on quoting a
        // confident percentage over the smaller number without saying anything had changed.
        var now = DateTimeOffset.UtcNow;
        var tenantId = Guid.NewGuid();
        var siteId = Guid.NewGuid();
        var checkId = Guid.NewGuid();

        using (var seed = fixture.ContextFor(tenantId))
        {
            seed.Tenants.Add(new Tenant
            {
                Id = tenantId,
                Name = "Interval Change",
                Plan = PlanTier.Free,
                IsActive = true,
                CreatedAt = now.AddDays(-1),
            });
            seed.Sites.Add(new Site { Id = siteId, Name = "interval.example", CreatedAt = now.AddDays(-1) });
            seed.Checks.Add(new Check
            {
                Id = checkId,
                SiteId = siteId,
                Kind = CheckKind.Http,
                Scheme = CheckScheme.Https,
                Host = "interval.example",
                Path = "/",

                // The check is one minute TODAY. Its older observations are not.
                IntervalSeconds = 60,
                TimeoutMs = 5000,
                FailureThreshold = 2,
                IsEnabled = true,
                IsPublic = true,
                CreatedAt = now.AddHours(-12),
            });

            for (var step = 0; step < 72; step++)
            {
                seed.CheckResults.Add(Observation(checkId, now.AddHours(-12).AddMinutes(step * 5), 300));
            }

            for (var step = 0; step < 360; step++)
            {
                seed.CheckResults.Add(Observation(checkId, now.AddHours(-6).AddMinutes(step), 60));
            }

            await seed.SaveChangesAsync();
        }

        using var scope = _application.Services.CreateScope();
        var page = await scope.ServiceProvider
            .GetRequiredService<IStatusPageProjection>()
            .ForTenantAsync(tenantId, CancellationToken.None);

        var monitor = Assert.Single(Assert.Single(page!.Sites).Monitors);

        // Twelve hours of history must still measure twelve hours. Reading the current interval gives
        // 7.2, which is what this test is here to catch.
        Assert.True(
            monitor.Measured >= TimeSpan.FromHours(11.9),
            FormattableString.Invariant($"Twelve hours of history measured only {monitor.Measured}."));

        // And no percentage is published: twelve hours is under one per cent of the ninety days this
        // page is headed with, so there is no figure to give. The coverage is the answer instead.
        Assert.Null(monitor.UptimePercentage);
    }

    private static CheckResult Observation(Guid checkId, DateTimeOffset at, int intervalSeconds) => new()
    {
        CheckId = checkId,
        ScheduledFor = at,
        CheckedAt = at,
        Status = CheckStatus.Up,
        IntervalSeconds = intervalSeconds,
        ResponseMs = 42,
        StatusCode = 200,
    };

    public void Dispose() => _application.Dispose();

    private PulseBrowser Browser() => new(_application.CreateClient());

    private string Email() =>
        FormattableString.Invariant($"person{Interlocked.Increment(ref _accounts)}-{Guid.NewGuid():N}@example.com");
}
