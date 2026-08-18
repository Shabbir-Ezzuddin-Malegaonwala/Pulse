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

            await browser.AddHttpCheckAsync(siteId, "http://localhost:1/shown", 60);
            await browser.AddHttpCheckAsync(siteId, "http://localhost:1/hidden", 60);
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

        Assert.Equal(DemoData.Checks.Count, monitors.Count);
        Assert.True(
            monitors.Count(m => m.Status is CheckStatus.Down) <= 2,
            "The demo account exists to show a product that mostly works.");
        Assert.All(monitors, m => Assert.NotNull(m.UptimePercentage));
    }

    public void Dispose() => _application.Dispose();

    private PulseBrowser Browser() => new(_application.CreateClient());

    private string Email() =>
        FormattableString.Invariant($"person{Interlocked.Increment(ref _accounts)}-{Guid.NewGuid():N}@example.com");
}
