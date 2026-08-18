using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Dashboard;
using Pulse.Web.Demo;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class DashboardSmokeTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    public async Task TheLandingPageOffersBothDoors()
    {
        using var client = _application.CreateClient();

        var response = await client.GetAsync(new Uri("/", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("View live demo", body, StringComparison.Ordinal);
        Assert.Contains("Sign in", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDemoRendersTheAnswerAndTheSitesBehindIt()
    {
        using var client = _application.CreateClient();

        var response = await client.GetAsync(new Uri("/demo", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        using var scope = _application.Services.CreateScope();
        var expected = await scope.ServiceProvider
            .GetRequiredService<IDashboardProjection>()
            .ForTenantAsync(DemoData.TenantId, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Read-only demo", body, StringComparison.Ordinal);
        Assert.Contains(expected.Availability.Headline, body, StringComparison.Ordinal);
        Assert.Contains(DemoData.Primary.Name, body, StringComparison.Ordinal);
        Assert.Contains(DemoData.Secondary.Name, body, StringComparison.Ordinal);
        Assert.Contains("Demo history before", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRefreshFragmentRendersTheSameSectionsWithoutTheLayout()
    {
        using var client = _application.CreateClient();

        var body = await client.GetStringAsync(new Uri("/demo/fragment", UriKind.Relative));

        Assert.DoesNotContain("<html", body, StringComparison.Ordinal);
        Assert.Contains("Recent observations", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSignedInDoorsRefuseAnAnonymousVisitor()
    {
        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        foreach (var path in new[] { "/dashboard", "/sites" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Contains("/Identity/Account/Login", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("/demo/healthy")]
    [InlineData("/demo/missing-content")]
    public async Task TheDemoTargetsAnswerWithoutAuthentication(string path)
    {
        using var client = _application.CreateClient();

        var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public void Dispose() => _application.Dispose();
}
