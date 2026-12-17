using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Pulse.Web.Tests;

// A 404 that returns an empty body reads as the site being broken rather than the address being
// wrong. The status code alone is not the guarantee; a body carrying a way onward is.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class StatusCodePageTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    public async Task AnUnknownAddressReturnsNotFoundWithAPageAndAWayOnward()
    {
        using var client = _application.CreateClient();

        var response = await client.GetAsync(new Uri("/no-such-page-exists", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        // The status code is kept, and the body is not empty: both halves are the point.
        Assert.NotEmpty(body);
        Assert.Contains("Nothing at that address", body, StringComparison.Ordinal);
        Assert.Contains("href", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheNotFoundPageCarriesTheSiteChromeRatherThanBeingBare()
    {
        using var client = _application.CreateClient();

        // GetStringAsync throws on a non-2xx, and this page is deliberately a 404, so the response
        // is read rather than the shortcut used.
        using var response = await client.GetAsync(new Uri("/nothing/here", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        // A branded page and a framework default are both "a body"; only one of them is the fix.
        Assert.Contains("Pulse", body, StringComparison.Ordinal);
        Assert.Contains("pulse.css", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASignedOutVisitorIsOfferedThePublicWayOnward()
    {
        using var client = _application.CreateClient();

        using var response = await client.GetAsync(new Uri("/missing", UriKind.Relative));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("See the live demo", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Go to your dashboard", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLandingPageStaysReachableWithoutSigningIn()
    {
        // HomeController carries no [Authorize] today and would break the moment the authorisation
        // fallback becomes fail-closed. This asserts the exemption that keeps it public.
        using var client = _application.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var path in new[] { "/", "/Home/Privacy" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    public void Dispose() => _application.Dispose();
}
