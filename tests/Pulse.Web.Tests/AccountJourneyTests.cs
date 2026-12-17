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

        var response = await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 300);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var context = fixture.ContextFor(tenantId);
        var schedule = await context.CheckSchedules.SingleAsync();

        Assert.Equal(tenantId, schedule.TenantId);
        // Start times are spread across one interval so a batch created together does not fire together.
        Assert.InRange(schedule.NextRunAt, before, before.AddSeconds(300));
        Assert.Equal(CheckStatus.Pending, schedule.LatestStatus);
    }

    [Fact]
    public async Task ChecksCreatedInTheSameSecondDoNotAllFireInTheSameSecond()
    {
        // Ten checks added in one sitting would otherwise share a first-run time and then stay in step
        // for ever, turning a steady trickle of probes into a spike every interval. The offset is
        // derived from the check's own id, so it is deterministic rather than random.
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Spread", email);
        await browser.AddSiteAsync("spread.example");

        var tenantId = await TenantIdAsync(email);
        var siteId = await SiteIdAsync(tenantId);

        for (var index = 0; index < 6; index++)
        {
            await browser.AddHttpCheckAsync(
                siteId,
                FormattableString.Invariant($"http://localhost/demo/healthy?n={index}"),
                300);
        }

        using var context = fixture.ContextFor(tenantId);
        var starts = await context.CheckSchedules.Select(s => s.NextRunAt).ToListAsync();

        Assert.Equal(6, starts.Count);
        Assert.True(
            starts.Distinct().Count() >= 5,
            FormattableString.Invariant($"Six checks created together took only {starts.Distinct().Count()} distinct start times."));
    }

    [Fact]
    public async Task RegisteringAnAddressThatAlreadyHasAnAccountSaysSoInOurOwnWords()
    {
        // Identity's own wording names the address back at the caller - "Username 'x@y.com' is already
        // taken" - which is the same oracle Login and ForgotPassword refuse to be. It cannot be hidden
        // entirely here, and the auth rate limit is what actually bounds the attack, but the sentence
        // is ours and it tells a real person what to do next.
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("First Time", email);

        using var second = Browser();
        var response = await second.SubmitAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.Organisation"] = "Second Time",
                ["Input.Email"] = email,
                ["Input.Password"] = "correcthorsebattery",
                ["Input.ConfirmPassword"] = "correcthorsebattery",
            });

        var body = await response.Content.ReadAsStringAsync();
        response.Dispose();

        Assert.Contains("already has an account", body, StringComparison.Ordinal);
        Assert.DoesNotContain("is already taken", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCheckFormSaysHowManyAreLeftBeforeAnybodyIsRefused()
    {
        // The limit appeared only when somebody hit it, and the refusal then pointed at a plan that
        // cannot be bought, whose pricing page pointed at a contact address that is not configured.
        // Three pages of redirection ending nowhere.
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Counting", email);
        await browser.AddSiteAsync("counting.example");

        var siteId = await SiteIdAsync(await TenantIdAsync(email));
        var form = await browser.GetAsync(FormattableString.Invariant($"/sites/{siteId}/checks/create"));

        Assert.Contains("10 of 10 checks left on the Free plan", form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFreeTenantCannotCheckFasterThanItsPlanAllows()
    {
        // The interval is the second tier lever after the check quota, and nothing enforced it: a Free
        // tenant could set thirty seconds and take ten times the capacity the plan is priced for.
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Too Fast", email);
        await browser.AddSiteAsync("toofast.example");

        var siteId = await SiteIdAsync(await TenantIdAsync(email));
        var refused = await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 30);
        var body = await refused.Content.ReadAsStringAsync();

        Assert.Contains("Free plan checks at most once every 300 seconds", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFormStatesTheFloorBeforeAnybodyIsRefusedByIt()
    {
        // A rule someone can only discover by being turned down is a rule they were never told.
        using var browser = Browser();
        var email = Email();

        await browser.RegisterAsync("Told First", email);
        await browser.AddSiteAsync("toldfirst.example");

        var siteId = await SiteIdAsync(await TenantIdAsync(email));
        var form = await browser.GetAsync(FormattableString.Invariant($"/sites/{siteId}/checks/create"));

        Assert.Contains("Between 300 and 3600 seconds", form, StringComparison.Ordinal);
        Assert.Contains("Free plan", form, StringComparison.Ordinal);

        // And the box is not pre-filled with a number the form will then turn down.
        Assert.Contains("value=\"300\"", form, StringComparison.Ordinal);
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
            await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 300);
        }

        var refused = await browser.AddHttpCheckAsync(siteId, "http://localhost/demo/healthy", 300);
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

        var refused = await browser.AddHttpCheckAsync(siteId, "http://192.168.10.10/health", 300);
        var body = await refused.Content.ReadAsStringAsync();

        Assert.Contains("private network", body, StringComparison.Ordinal);

        using var context = fixture.ContextFor(tenantId);

        Assert.Empty(await context.Checks.ToListAsync());
    }

    [Fact]
    public async Task WritingToAnotherTenantsSiteOverHttpIsRefusedAndStoresNothing()
    {
        using var mine = Browser();
        using var theirs = Browser();
        var myEmail = Email();
        var theirEmail = Email();

        await mine.RegisterAsync("Mine", myEmail);
        await theirs.RegisterAsync("Theirs", theirEmail);
        await mine.AddSiteAsync("mine.example");
        await theirs.AddSiteAsync("theirs.example");

        var theirTenant = await TenantIdAsync(theirEmail);
        var theirSite = await SiteIdAsync(theirTenant);
        var mySite = await SiteIdAsync(await TenantIdAsync(myEmail));

        // A signed-in account with a valid antiforgery token, aiming at a site it does not own.
        var response = await mine.PostWithTokenBorrowedFromAsync(
            FormattableString.Invariant($"/sites/{mySite}/checks/create"),
            FormattableString.Invariant($"/sites/{theirSite}/checks/create"),
            new Dictionary<string, string>
            {
                ["Kind"] = "Http",
                ["Url"] = "http://localhost/demo/healthy",
                ["IntervalSeconds"] = "300",
                ["TimeoutMs"] = "5000",
                ["FailureThreshold"] = "2",
            });

        // The status code is secondary. What matters is whether anything was written.
        using var context = fixture.ContextFor(theirTenant);
        var written = await context.Checks.ToListAsync();

        Assert.True(
            written.Count == 0,
            FormattableString.Invariant(
                $"Cross-tenant write stored {written.Count} check(s); response was {response.StatusCode}."));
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
