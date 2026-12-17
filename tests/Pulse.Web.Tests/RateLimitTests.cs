using System.Net;
using Pulse.Web.Security;

namespace Pulse.Web.Tests;

// Classification decides what a request costs when it is repeated. It is a pure function on the
// request's shape so that a new endpoint inherits a limit instead of being born unlimited.
public sealed class RequestClassifierTests
{
    [Theory]
    [InlineData("/Identity/Account/Login")]
    [InlineData("/Identity/Account/Register")]
    [InlineData("/Identity/Account/ForgotPassword")]
    [InlineData("/Identity/Account/ResetPassword")]
    public void EverySurfaceWhereGuessingHasValueIsCountedAsAuth(string path) =>
        Assert.Equal(RequestClass.Auth, RequestClassifier.For("POST", path, authenticated: false));

    [Fact]
    public void ReadingTheSignInFormIsAPageViewAndNotAnAttempt()
    {
        // Five per fifteen minutes on the GET would lock a person out of the very screen that
        // explains why they are locked out.
        Assert.Equal(RequestClass.Public, RequestClassifier.For("GET", "/Identity/Account/Login", authenticated: false));
    }

    [Fact]
    public void RunNowIsCountedApartFromEveryOtherWrite()
    {
        // It is not a database write. It makes us connect to a host the caller chose, from our
        // address, which is the one thing here that costs somebody else.
        var path = FormattableString.Invariant($"/checks/{Guid.NewGuid()}/run");

        Assert.Equal(RequestClass.Probe, RequestClassifier.For("POST", path, authenticated: true));
    }

    [Theory]
    [InlineData("GET", RequestClass.Read)]
    [InlineData("HEAD", RequestClass.Read)]
    [InlineData("POST", RequestClass.Write)]
    [InlineData("DELETE", RequestClass.Write)]
    public void SignedInTrafficSplitsByWhetherItChangesAnything(string method, RequestClass expected) =>
        Assert.Equal(expected, RequestClassifier.For(method, "/checks", authenticated: true));

    [Fact]
    public void AnEndpointNobodyThoughtAboutStillGetsALimit()
    {
        // The point of classifying by shape: a controller added next month is limited before anyone
        // remembers to say so.
        Assert.Equal(RequestClass.Public, RequestClassifier.For("GET", "/something/invented/later", authenticated: false));
        Assert.Equal(RequestClass.Write, RequestClassifier.For("PUT", "/something/invented/later", authenticated: true));
    }

    [Theory]
    [InlineData("/css/site.css")]
    [InlineData("/js/app.js")]
    [InlineData("/favicon.ico")]
    public void StylesheetsAndScriptsAreNotCountedAgainstAPageBudget(string path)
    {
        // One page view fetches several of these. Counting them would throttle ordinary reading long
        // before it throttled anything worth stopping.
        Assert.Equal(RequestClass.Asset, RequestClassifier.For("GET", path, authenticated: false));
    }

    [Theory]
    [InlineData("/demo/slow/anything.css")]
    [InlineData("/dashboard/x.js")]
    [InlineData("/anything/at/all.png")]
    public void APathIsNotAnAssetJustBecauseItHasADotInIt(string path)
    {
        // The extension test ran before every other rule, and assets took no permit at all - not a
        // generous budget, none. So any URL ending in a dot voided the anonymous limit entirely, and
        // /demo/slow/{**page} is a real route that holds a request for two and a half seconds.
        Assert.NotEqual(RequestClass.Asset, RequestClassifier.For("GET", path, authenticated: false));
    }

    [Fact]
    public void EvenStylesheetsHaveACeiling()
    {
        // Generous, because one page view fetches several - but a ceiling, because "no limiter" is
        // not a budget, it is an absence of one.
        var asset = RateLimits.For(RequestClass.Asset);

        Assert.True(asset.Permits > RateLimits.For(RequestClass.Public).Permits);
        Assert.True(asset.Permits > 0, "An unlimited class is a hole, however harmless it looks.");
    }

    [Fact]
    public void ProbeIsStricterThanEveryOtherClass()
    {
        var probe = RateLimits.For(RequestClass.Probe);
        var write = RateLimits.For(RequestClass.Write);

        Assert.True(probe.Permits < write.Permits);
        Assert.Equal(probe.Window, write.Window);
    }

    [Fact]
    public void AuthIsTheStrictestSurfaceInTheProduct()
    {
        var auth = RateLimits.For(RequestClass.Auth);

        Assert.Equal(5, auth.Permits);
        Assert.Equal(TimeSpan.FromMinutes(15), auth.Window);
    }
}

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class RateLimitEnforcementTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Fact]
    public async Task TheSixthSignInAttemptInTheWindowIsRefused()
    {
        // A spray across many accounts defeats per-account lockout entirely: one wrong password each,
        // never five against the same person. This is the limit that sees it.
        using var browser = new PulseBrowser(_application.CreateClient());
        var statuses = new List<HttpStatusCode>();

        for (var attempt = 1; attempt <= 6; attempt++)
        {
            var email = FormattableString.Invariant($"nobody{attempt}-{Guid.NewGuid():N}@example.com");
            var response = await browser.SubmitAsync(
                "/Identity/Account/Login",
                new Dictionary<string, string>
                {
                    ["Input.Email"] = email,
                    ["Input.Password"] = "not-the-password",
                    ["Input.RememberMe"] = "false",
                });

            statuses.Add(response.StatusCode);
            response.Dispose();
        }

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses[..5]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    [Fact]
    public async Task ARefusalRendersThePageRatherThanAnEmptyBody()
    {
        using var browser = new PulseBrowser(_application.CreateClient());
        HttpResponseMessage? refused = null;

        for (var attempt = 1; attempt <= 6 && refused is null; attempt++)
        {
            var response = await browser.SubmitAsync(
                "/Identity/Account/ForgotPassword",
                new Dictionary<string, string>
                {
                    ["Input.Email"] = FormattableString.Invariant($"x{attempt}-{Guid.NewGuid():N}@example.com"),
                });

            if (response.StatusCode is HttpStatusCode.TooManyRequests)
            {
                refused = response;
                break;
            }

            response.Dispose();
        }

        Assert.NotNull(refused);

        var body = await refused.Content.ReadAsStringAsync();
        refused.Dispose();

        // A blank 429 reads as the site being broken. It is a refusal, and it should say so.
        Assert.Contains("Too many attempts", body, StringComparison.Ordinal);
    }

    public void Dispose() => _application.Dispose();
}
