using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Web.Security;

namespace Pulse.Web.Tests;

// Two rules that no single feature owns, so nothing else would notice them going missing.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed class SecurityPostureTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Theory]
    [InlineData("/")]
    [InlineData("/Identity/Account/Login")]
    [InlineData("/nothing-is-here")]
    public async Task EveryResponseCarriesTheHeadersIncludingTheOnesNobodyMeantToServe(string path)
    {
        // Errors and unmatched addresses are responses too, and a header set only on the happy path
        // is missing exactly where an injected page would be rendered.
        using var client = _application.CreateClient();
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(SecurityHeaders.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Contains("camera=()", Assert.Single(response.Headers.GetValues("Permissions-Policy")), StringComparison.Ordinal);
    }

    [Fact]
    public void TheContentPolicyNeverPermitsInlineScript()
    {
        // The whole value of the policy is here. Weakening it is the natural response to the first
        // inline script somebody adds, which is why the product must not contain one.
        Assert.DoesNotContain("unsafe-inline", SecurityHeaders.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", SecurityHeaders.ContentSecurityPolicy, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEndpointThatSaysNothingIsDeniedRatherThanOpen()
    {
        // The value of the fallback policy is entirely in endpoints that carry no attribute, so
        // asserting it through /dashboard or /sites proves nothing - those already say [Authorize],
        // and the test stays green with the policy removed. This asks the container what the default
        // actually is.
        var policies = _application.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var fallback = await policies.GetFallbackPolicyAsync();

        Assert.NotNull(fallback);
        Assert.Contains(fallback.Requirements, r => r is DenyAnonymousAuthorizationRequirement);
    }

    [Theory]
    [InlineData("/dashboard")]
    [InlineData("/sites")]
    public async Task AnAuthenticatedPageIsNotServedToAStranger(string path)
    {
        // Redirects are not followed here on purpose: following one lands on the sign-in page, which
        // answers 200, and an assertion on the final status would pass whether the door was locked
        // or wide open.
        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/demo")]
    [InlineData("/Identity/Account/Register")]
    public async Task ThePublicWayInStaysOpenAfterAuthorisationWasMadeFailClosed(string path)
    {
        // The fallback policy denies anything that does not say otherwise. That is the point, and it
        // is also how a landing page disappears behind a login without anyone noticing.
        using var client = _application.CreateClient();
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnAddressThatMatchesNothingSaysSoRatherThanAskingForASignIn()
    {
        using var client = _application.CreateClient();
        using var response = await client.GetAsync(new Uri("/no-such-page", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/css/pulse.css", "text/css")]
    [InlineData("/js/live.js", "text/javascript")]
    public async Task AStylesheetIsServedToASignedOutVisitorAsAStylesheet(string path, string contentType)
    {
        // The fallback policy denies anything that does not say otherwise, and a static asset says
        // nothing - so every stylesheet and script was redirected to the sign-in page and the whole
        // site rendered unstyled to anybody not logged in. The suite stayed green throughout, because
        // a test client asks for pages and never asks for the CSS. Only opening a browser found it.
        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/Identity/Account/RegisterConfirmation?email=someone@example.com")]
    [InlineData("/Identity/Account/ResendEmailConfirmation")]
    [InlineData("/Identity/Account/ConfirmEmail")]
    [InlineData("/Identity/Account/Lockout")]
    [InlineData("/Identity/Account/ExternalLogin")]
    [InlineData("/Identity/Account/Manage/DeletePersonalData")]
    [InlineData("/Identity/Account/Manage/ChangePassword")]
    public async Task TheFrameworksUnreviewedIdentityPagesAreNotPartOfThisProduct(string path)
    {
        // AddDefaultIdentity ships a whole Razor class library of pages nobody here has read. One of
        // them, RegisterConfirmation, answered 200 for an address that has an account and 404 for one
        // that does not - anonymous account enumeration, handing out exactly the fact that Login and
        // ForgotPassword are carefully written not to reveal. Another, DeletePersonalData, removes the
        // last user of an account while its checks carry on probing somebody's website for ever.
        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AnAddressWithAnAccountIsIndistinguishableFromOneWithout()
    {
        // The test that matters is not that the page is gone but that the fact is no longer leaked:
        // the two requests must be identical to a stranger.
        using var browser = new PulseBrowser(_application.CreateClient());
        var email = FormattableString.Invariant($"known-{Guid.NewGuid():N}@example.com");

        await browser.RegisterAsync("Known Account", email);

        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var known = await client.GetAsync(new Uri("/Identity/Account/RegisterConfirmation?email=" + email, UriKind.Relative));
        using var unknown = await client.GetAsync(new Uri("/Identity/Account/RegisterConfirmation?email=nobody@example.com", UriKind.Relative));

        Assert.Equal(unknown.StatusCode, known.StatusCode);
        Assert.Equal(
            await unknown.Content.ReadAsStringAsync(),
            await known.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/Identity/Account/Login")]
    [InlineData("/Identity/Account/Register")]
    [InlineData("/Identity/Account/ForgotPassword")]
    public async Task ThePagesThisProductActuallyWroteStillWork(string path)
    {
        // The allow-list is the risk here: block one page too many and people cannot sign in.
        using var client = _application.CreateClient();
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task TheSessionCookieIsTheOneTheDecisionDescribes()
    {
        // SPEC-01 D-13 was written and never built. The cookie carried the framework's own name,
        // which advertises the stack to anybody reading response headers, and its Secure flag was
        // SameAsRequest - so behind a proxy that terminates TLS and forwards plain HTTP, the session
        // cookie shipped without Secure.
        // Redirects are not followed: Set-Cookie rides on the 302 out of registration, and a client
        // that follows it hands back the dashboard, which sets nothing.
        using var browser = new PulseBrowser(
            _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));
        var email = FormattableString.Invariant($"cookie-{Guid.NewGuid():N}@example.com");

        using var response = await browser.RegisterAsync("Cookie Check", email);
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : [];
        var session = cookies.Find(c => c.StartsWith("pulse.auth", StringComparison.Ordinal));

        Assert.NotNull(session);
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", session, StringComparison.OrdinalIgnoreCase);

        // And the framework's own name is gone, rather than sitting alongside ours.
        Assert.DoesNotContain(cookies, c => c.StartsWith(".AspNetCore.Identity.Application", StringComparison.Ordinal));
    }

    public void Dispose() => _application.Dispose();
}
