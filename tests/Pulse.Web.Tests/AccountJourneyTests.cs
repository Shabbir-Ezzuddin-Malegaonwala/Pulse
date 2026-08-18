using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Demo;
using Pulse.Web.Domain;
using Pulse.Web.Management;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class AccountJourneyTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);
    private int _accounts;

    [Fact]
    public async Task RegisteringCreatesATenantAndTheNewUserCarriesItsId()
    {
        using var browser = Browser();
        var email = Email();

        var response = await browser.RegisterAsync("Northwind Trading", email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var context = fixture.ContextFor(Guid.Empty);
        var user = await context.Users.SingleAsync(u => u.Email == email);
        var tenant = await context.Tenants.SingleAsync(t => t.Id == user.TenantId);

        Assert.NotEqual(Guid.Empty, user.TenantId);
        Assert.Equal("Northwind Trading", tenant.Name);
        Assert.Equal(PlanTier.Free, tenant.Plan);
        Assert.True(tenant.IsActive);
    }

    [Fact]
    public async Task TwoOrganisationsWithTheSameNameBothGetTheirOwnTenant()
    {
        using var first = Browser();
        using var second = Browser();
        var firstEmail = Email();
        var secondEmail = Email();

        await first.RegisterAsync("Acme", firstEmail);
        await second.RegisterAsync("Acme", secondEmail);

        using var context = fixture.ContextFor(Guid.Empty);
        var firstTenant = await context.Users.Where(u => u.Email == firstEmail).Select(u => u.TenantId).SingleAsync();
        var secondTenant = await context.Users.Where(u => u.Email == secondEmail).Select(u => u.TenantId).SingleAsync();

        Assert.NotEqual(Guid.Empty, firstTenant);
        Assert.NotEqual(firstTenant, secondTenant);
    }

    [Fact]
    public async Task ASignedInUserSeesOnlyTheirOwnSites()
    {
        using var mine = Browser();
        using var theirs = Browser();

        await mine.RegisterAsync("Mine", Email());
        await theirs.RegisterAsync("Theirs", Email());
        await mine.AddSiteAsync("mine-only.example");
        await theirs.AddSiteAsync("theirs-only.example");

        var page = await mine.GetAsync("/sites");

        Assert.Contains("mine-only.example", page, StringComparison.Ordinal);
        Assert.DoesNotContain("theirs-only.example", page, StringComparison.Ordinal);
        Assert.DoesNotContain(DemoData.Website.Name, page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreatingACheckAlsoCreatesItsScheduleWithinOneInterval()
    {
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Scheduled", email);
        await browser.AddSiteAsync("scheduled.example");

        var tenantId = await TenantIdAsync(email);
        var siteId = await SiteIdAsync(tenantId);
        var before = DateTimeOffset.UtcNow;

        var response = await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 60);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var context = fixture.ContextFor(tenantId);
        var schedule = await context.CheckSchedules.SingleAsync();

        Assert.Equal(tenantId, schedule.TenantId);
        Assert.InRange(schedule.NextRunAt, before, before.AddSeconds(60));
        Assert.Equal(CheckStatus.Pending, schedule.LatestStatus);
    }

    [Fact]
    public async Task ExceedingTheFreePlanCheckLimitIsRefusedWithTheLimitNamed()
    {
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Crowded", email);
        await browser.AddSiteAsync("crowded.example");

        var tenantId = await TenantIdAsync(email);
        var siteId = await SiteIdAsync(tenantId);
        var limit = Plans.CheckLimit(PlanTier.Free);

        for (var index = 0; index < limit; index++)
        {
            await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 60);
        }

        var refused = await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 60);
        var body = await refused.Content.ReadAsStringAsync();

        Assert.Contains(limit.ToString(CultureInfo.InvariantCulture), body, StringComparison.Ordinal);
        Assert.Contains("Free plan", body, StringComparison.Ordinal);

        using var context = fixture.ContextFor(tenantId);

        Assert.Equal(limit, await context.Checks.CountAsync());
    }

    [Fact]
    public async Task ATargetInsideAPrivateNetworkIsRefused()
    {
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Private", email);
        await browser.AddSiteAsync("private.example");

        var tenantId = await TenantIdAsync(email);
        var siteId = await SiteIdAsync(tenantId);

        var refused = await browser.AddHttpCheckAsync(siteId, "http://192.168.10.10/health", 60);
        var body = await refused.Content.ReadAsStringAsync();

        Assert.Contains("private network", body, StringComparison.Ordinal);

        using var context = fixture.ContextFor(tenantId);

        Assert.Empty(await context.Checks.ToListAsync());
    }

    public void Dispose() => _application.Dispose();

    private PulseBrowser Browser() => new(_application.CreateClient());

    private string Email() =>
        FormattableString.Invariant($"person{Interlocked.Increment(ref _accounts)}-{Guid.NewGuid():N}@example.com");

    private async Task<Guid> TenantIdAsync(string email)
    {
        using var context = fixture.ContextFor(Guid.Empty);

        return await context.Users.Where(u => u.Email == email).Select(u => u.TenantId).SingleAsync();
    }

    private async Task<Guid> SiteIdAsync(Guid tenantId)
    {
        using var context = fixture.ContextFor(tenantId);

        return await context.Sites.Select(s => s.Id).SingleAsync();
    }
}
