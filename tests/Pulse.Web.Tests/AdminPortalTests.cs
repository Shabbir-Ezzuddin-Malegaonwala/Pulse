using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Administration;
using Pulse.Web.Dashboard;
using Pulse.Web.Data;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

// The administrator sees every account and everything in it - a deliberate decision, because when
// something goes wrong every customer arrives at the administrator. It inverts the one rule the rest
// of this codebase enforces, so these tests are about the two things holding it in place: the role
// cannot be reached from a request, and every cross-account read leaves a record.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class AdminPortalTests(PostgresFixture fixture) : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly PulseApplication _application = new(fixture.ConnectionString);
    private readonly List<ApplicationDbContext> _contexts = [];
    private int _accounts;

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/accounts")]
    [InlineData("/admin/activity")]
    public async Task NobodySignedOutReachesTheAdminPortal(string path)
    {
        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/accounts")]
    [InlineData("/admin/activity")]
    public async Task AnOrdinaryCustomerCannotReachTheAdminPortal(string path)
    {
        // The whole product is built so that one account cannot read another. A signed-in customer
        // finding this portal would defeat that in a single request.
        using var browser = Browser();
        await browser.RegisterAsync("Ordinary Customer", Email());

        using var response = await browser.GetResponseAsync(path);

        // Asserted on where the request ended up, not on its status. The client follows redirects, so
        // a refusal lands on the access-denied page and answers 200 - and a test reading only the
        // status would pass whether the door was locked or wide open.
        Assert.NotEqual(path, response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.DoesNotContain("Busiest accounts", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SigningUpDoesNotGrantTheAdministratorRole()
    {
        // The role is granted at start-up from configuration and nowhere else. If registration could
        // reach it - through a form field, a default, a copied claim - the portal would be open to
        // anyone who could sign up.
        var email = Email();

        using (var browser = Browser())
        {
            await browser.RegisterAsync("Hopeful", email);
        }

        using var scope = _application.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.False(await users.IsInRoleAsync(user, PlatformAdmin.Role));
    }

    [Fact]
    public async Task TheAdministratorsOwnAddressCannotBeClaimedBySigningUp()
    {
        // The seeder grants the role to whichever account matches the configured address, and
        // registration is anonymous and unverified. Without reserving the address, somebody who
        // learned it could sign up as it before the real administrator did and be handed every
        // account on the next restart. The role is granted at start-up; the SELECTOR for it was a
        // value a request could claim.
        using var browser = new PulseBrowser(
            _application.WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                    services.Configure<PlatformAdminOptions>(o => o.Email = "reserved@example.com")))
                .CreateClient());

        var response = await browser.SubmitAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.Organisation"] = "Impostor",
                ["Input.Email"] = "RESERVED@example.com",
                ["Input.Password"] = "correcthorsebattery",
                ["Input.ConfirmPassword"] = "correcthorsebattery",
            });

        var body = await response.Content.ReadAsStringAsync();
        response.Dispose();

        Assert.Contains("cannot be registered here", body, StringComparison.Ordinal);

        // And it says nothing about why. Confirming that this address is the administrator's would
        // hand an attacker the one fact they came for.
        Assert.DoesNotContain("administrator", body, StringComparison.OrdinalIgnoreCase);

        using var scope = _application.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        Assert.Null(await users.FindByEmailAsync("reserved@example.com"));
    }

    [Fact]
    public async Task TheAdministratorSeesEveryAccountAndEverythingInIt()
    {
        // This is the decision, stated as a test: full access, on purpose.
        var (tenantId, name) = await SeedAccountAsync("Watched Ltd", "watched.example");

        var detail = await PlatformFor().AccountAsync(tenantId, "admin@example.com", CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(name, detail.Account.Name);
        Assert.Single(detail.Users);
        Assert.Equal("watched.example", Assert.Single(detail.Sites).Name);
        Assert.Single(Assert.Single(detail.Sites).Checks);
        Assert.Single(detail.Incidents);
    }

    [Fact]
    public async Task OpeningAnAccountIsRecordedAgainstTheAdministratorWhoOpenedIt()
    {
        // Not a restraint on the administrator - it is what answers the customer who later asks what
        // was looked at, and it is the administrator who has to answer them.
        var (tenantId, name) = await SeedAccountAsync("Recorded Ltd", "recorded.example");
        var platform = PlatformFor();

        await platform.AccountAsync(tenantId, "admin@example.com", CancellationToken.None);

        var activity = await platform.ActivityAsync(10, CancellationToken.None);
        var entry = Assert.Single(activity, a => a.TenantName == name && a.Kind == AdminActionKind.ViewedAccount);

        Assert.Equal("admin@example.com", entry.AdministratorEmail);
    }

    [Fact]
    public async Task RaisingAnAccountsPlanIsTheMechanismBehindThePricingPagesPromise()
    {
        // Both /pricing and /contact say limits are raised by hand in the meantime. Until this
        // existed, "by hand" meant editing the database directly, which is not a mechanism at all.
        var (tenantId, name) = await SeedAccountAsync("Growing Ltd", "growing.example");
        var platform = PlatformFor();

        var changed = await platform.ChangePlanAsync(
            tenantId,
            PlanTier.Professional,
            "asked for more checks by email",
            "admin@example.com",
            CancellationToken.None);

        Assert.True(changed);

        using var reader = fixture.ContextFor(tenantId);
        var tenant = await reader.Tenants.SingleAsync(t => t.Id == tenantId);

        Assert.Equal(PlanTier.Professional, tenant.Plan);

        var entry = Assert.Single(
            await platform.ActivityAsync(10, CancellationToken.None),
            a => a.TenantName == name && a.Kind == AdminActionKind.ChangedPlan);

        // The reason travels with the change, because the person reading this later is usually the
        // one who made it, months on, wondering why.
        Assert.Contains("Free to Professional", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("asked for more checks", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuspendingAnAccountIsRecordedWithItsReason()
    {
        // The terms say an account may be suspended and that we will say why. This is the mechanism
        // behind that sentence.
        var (tenantId, name) = await SeedAccountAsync("Suspended Ltd", "suspended.example");
        var platform = PlatformFor();

        await platform.SetActiveAsync(tenantId, isActive: false, "probing addresses it does not own", "admin@example.com", CancellationToken.None);

        using var reader = fixture.ContextFor(tenantId);

        Assert.False((await reader.Tenants.SingleAsync(t => t.Id == tenantId)).IsActive);

        var entry = Assert.Single(
            await platform.ActivityAsync(10, CancellationToken.None),
            a => a.TenantName == name && a.Kind == AdminActionKind.Suspended);

        Assert.Contains("does not own", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOverviewCountsEveryAccountRatherThanOne()
    {
        await SeedAccountAsync("First Ltd", "first.example");
        await SeedAccountAsync("Second Ltd", "second.example");

        var overview = await PlatformFor().OverviewAsync(CancellationToken.None);

        Assert.True(overview.Accounts >= 2);
        Assert.True(overview.Checks >= 2);
    }

    public void Dispose()
    {
        foreach (var context in _contexts)
        {
            context.Dispose();
        }

        _application.Dispose();
    }

    // Built against a context with no tenant established. Everything the portal reads is behind
    // IgnoreQueryFilters, so an unset tenant is exactly the condition it has to work under - and if
    // any read ever forgets, it returns nothing rather than somebody else's data.
    private PlatformService PlatformFor()
    {
        var context = fixture.ContextFor(Guid.Empty);

        _contexts.Add(context);

        return new PlatformService(context, new MonitoringHeartbeat(new FixedTimeProvider(_now)), new FixedTimeProvider(_now));
    }

    private PulseBrowser Browser() => new(_application.CreateClient());

    private string Email() =>
        FormattableString.Invariant($"person{Interlocked.Increment(ref _accounts)}-{Guid.NewGuid():N}@example.com");

    private async Task<(Guid TenantId, string Name)> SeedAccountAsync(string organisation, string siteName)
    {
        var tenantId = Guid.NewGuid();
        var name = organisation + " " + Guid.NewGuid().ToString("N")[..6];

        using var context = fixture.ContextFor(tenantId);
        var siteId = Guid.NewGuid();
        var checkId = Guid.NewGuid();

        context.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = name,
            Plan = PlanTier.Free,
            IsActive = true,
            CreatedAt = _now.AddDays(-30),
        });
        context.Users.Add(new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserName = $"owner-{tenantId:N}@example.com",
            NormalizedUserName = $"OWNER-{tenantId:N}@EXAMPLE.COM",
            Email = $"owner-{tenantId:N}@example.com",
            NormalizedEmail = $"OWNER-{tenantId:N}@EXAMPLE.COM",
            SecurityStamp = Guid.NewGuid().ToString(),
        });
        context.Sites.Add(new Site { Id = siteId, Name = siteName, CreatedAt = _now.AddDays(-30) });
        context.Checks.Add(new Check
        {
            Id = checkId,
            SiteId = siteId,
            Kind = CheckKind.Http,
            Scheme = CheckScheme.Https,
            Host = siteName,
            Path = "/",
            IntervalSeconds = 300,
            TimeoutMs = 5000,
            FailureThreshold = 2,
            IsEnabled = true,
            CreatedAt = _now.AddDays(-30),
        });
        context.CheckSchedules.Add(new CheckSchedule
        {
            CheckId = checkId,
            NextRunAt = _now.AddMinutes(5),
            LatestStatus = CheckStatus.Up,
            LastSuccessAt = _now.AddMinutes(-5),
            LastRunAt = _now.AddMinutes(-5),
        });
        context.CheckResults.Add(new CheckResult
        {
            CheckId = checkId,
            ScheduledFor = _now.AddMinutes(-5),
            CheckedAt = _now.AddMinutes(-5),
            Status = CheckStatus.Up,
            IntervalSeconds = 300,
            ResponseMs = 42,
            StatusCode = 200,
        });
        context.Incidents.Add(new Incident
        {
            Id = Guid.NewGuid(),
            CheckId = checkId,
            StartedAt = _now.AddDays(-2),
            ConfirmedAt = _now.AddDays(-2),
            ResolvedAt = _now.AddDays(-2).AddHours(1),
            ResolutionReason = ResolutionReason.Recovered,
            LastErrorKind = ErrorKind.Http,
        });

        await context.SaveChangesAsync();

        return (tenantId, name);
    }
}
