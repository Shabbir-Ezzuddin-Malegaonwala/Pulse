using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Pulse.Web.Management;
using Pulse.Web.Marketing;

namespace Pulse.Web.Tests;

// The pages a stranger reads before deciding whether to trust us. Each test asserts the promise the
// page exists to make, not merely that it rendered - a 200 with the wrong words on it is worse than
// a 404, because nobody investigates a page that loads.
[Collection(nameof(PostgresCollectionDefinition))]
public sealed partial class MarketingPageTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);

    [Theory]
    [InlineData("/")]
    [InlineData("/how-it-works")]
    [InlineData("/features")]
    [InlineData("/pricing")]
    [InlineData("/security")]
    [InlineData("/faq")]
    [InlineData("/help/glossary")]
    [InlineData("/about")]
    [InlineData("/contact")]
    [InlineData("/terms")]
    [InlineData("/cookies")]
    public async Task EveryMarketingPageOpensForSomebodyWithNoAccount(string path)
    {
        using var client = _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/how-it-works")]
    [InlineData("/features")]
    [InlineData("/pricing")]
    [InlineData("/security")]
    [InlineData("/faq")]
    [InlineData("/help/glossary")]
    [InlineData("/about")]
    [InlineData("/contact")]
    [InlineData("/terms")]
    [InlineData("/cookies")]
    public async Task EveryMarketingPageCanBeLeftAgain(string path)
    {
        // A page with no way onward is a dead end, and the footer is what every one of them shares.
        // It used to be a section declared by the landing page, so a page added later had none.
        var body = await ReadAsync(path);

        Assert.Contains("/pricing", body, StringComparison.Ordinal);
        Assert.Contains("/how-it-works", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePricingPageQuotesTheLimitsTheProductActuallyEnforces()
    {
        // The number a person reads here is the number the check form will refuse them by. Writing
        // them twice is how those two drift apart, so both come from Plans.
        var body = await ReadAsync("/pricing");

        foreach (var plan in PlanDetail.All)
        {
            Assert.Contains(plan.Name, body, StringComparison.Ordinal);
            Assert.Contains(
                Plans.CheckLimit(plan.Tier).ToString(System.Globalization.CultureInfo.InvariantCulture),
                body,
                StringComparison.Ordinal);
        }

        // Free is five minutes, and that is exactly what CheckService enforces.
        Assert.Equal(300, Plans.MinimumIntervalSeconds(Pulse.Web.Domain.PlanTier.Free));
        Assert.Contains("every 5 minutes", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePricingPageOffersNoWayToPayForSomethingThatCannotBeBought()
    {
        // There is no payment provider connected. A button that looks purchasable would be the one
        // lie this page cannot afford.
        var body = await ReadAsync("/pricing");

        Assert.Contains("Not yet purchasable", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Buy now", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Upgrade now", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheFeaturesPageSeparatesWhatExistsFromWhatDoesNot()
    {
        // Six capabilities were once written here in the present tense while none of them existed.
        var body = await ReadAsync("/features");

        Assert.Contains("What it does today", body, StringComparison.Ordinal);
        Assert.Contains("is not here yet", body, StringComparison.Ordinal);
        Assert.Contains("Webhook alerts", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HowItWorksStatesTheConfirmationRuleInPlainWords()
    {
        // The one idea a non-technical reader must leave with: a single failure is not an outage.
        var body = await ReadAsync("/how-it-works");

        Assert.Contains("One failed check is not an outage", body, StringComparison.Ordinal);
        Assert.Contains("never once answered", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheQuestionsPageAnswersTheOneThatIsAwkwardForUs()
    {
        // "You said my site was down when it was not" is the question that decides whether a buyer
        // trusts the product, and the honest answer includes our own single vantage point.
        var body = await ReadAsync("/faq");

        Assert.Contains("down when it was not", body, StringComparison.Ordinal);
        Assert.Contains("one place", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSecurityPageDescribesTheAttackTheProductInvites()
    {
        var body = await ReadAsync("/security");

        Assert.Contains("Resolve once", body, StringComparison.Ordinal);
        Assert.Contains("Redirects are not followed", body, StringComparison.Ordinal);

        // And it does not claim an audit nobody has performed.
        Assert.Contains("not been audited", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheGlossaryDefinesEveryWordTheProductUses()
    {
        var body = await ReadAsync("/help/glossary");

        foreach (var word in new[] { "Site", "Check", "Result", "Incident", "Alert", "Coverage", "Degraded" })
        {
            Assert.Contains(word, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheContactPageInventsNoAddressWhenNoneIsConfigured()
    {
        // An address nobody reads is worse than no address: somebody writes to it, hears nothing, and
        // concludes the product is abandoned. Nothing is configured on a fresh deployment, so the page
        // must say that rather than print something plausible.
        var body = await ReadAsync("/contact");

        Assert.Contains("No contact address is configured", body, StringComparison.Ordinal);
        Assert.DoesNotContain("@example.com", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheTermsRefuseToPromiseAnUptimeGuarantee()
    {
        // The one promise a monitoring product must not make, because it would be grading its own
        // paper - and it is precisely the promise a terms page is tempted to make.
        var body = await ReadAsync("/terms");

        Assert.Contains("do not offer a service level agreement", body, StringComparison.Ordinal);
        Assert.Contains("single location", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCookiePageNamesEveryCookieTheProductSets()
    {
        var body = await ReadAsync("/cookies");

        Assert.Contains("pulse.auth", body, StringComparison.Ordinal);
        Assert.Contains("Antiforgery", body, StringComparison.Ordinal);
        Assert.Contains("no cookie banner", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLandingPageAsksWhatMonitoringShouldTellYouBeforeListingFeatures()
    {
        // The reference product's second move, and the one this page used to skip: reframe the problem
        // before selling the mechanism. A feature list answers a question the reader has not asked yet.
        var body = await ReadAsync("/");

        Assert.Contains("What should availability monitoring actually tell you?", body, StringComparison.Ordinal);

        var reframe = body.IndexOf("What should availability monitoring", StringComparison.Ordinal);
        var features = body.IndexOf("What you can monitor", StringComparison.Ordinal);

        Assert.True(reframe < features, "The feature list appears before the question it answers.");
    }

    [Fact]
    public async Task TheLandingPageComparesLifeWithAndWithoutMonitoring()
    {
        var body = await ReadAsync("/");

        Assert.Contains("What changes when something is watching", body, StringComparison.Ordinal);
        Assert.Contains("Without anything watching", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLandingPageQuotesTheSamePlanFiguresAsEverywhereElse()
    {
        // It said "Every plan has every feature" and "intervals from every 30 seconds" long after the
        // free plan had been capped at five minutes. A landing page is the last place to find that out.
        var body = await ReadAsync("/");

        Assert.DoesNotContain("Every plan has every feature", body, StringComparison.Ordinal);
        Assert.Contains("every 5 minutes", body, StringComparison.Ordinal);

        // Decoded first: Razor escapes non-ASCII, so the rupee sign reaches the browser as a numeric
        // entity. It renders correctly; a test comparing the raw markup would be testing the encoder.
        var rendered = WebUtility.HtmlDecode(body);

        foreach (var plan in PlanDetail.All)
        {
            Assert.Contains(plan.Price, rendered, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheLandingPageUsesTheProductsOwnVocabulary()
    {
        // SPEC-01 fixes one word per idea. The pricing section counted "targets monitored" while every
        // other surface said checks, which is exactly the drift the glossary exists to stop.
        var body = await ReadAsync("/");

        Assert.DoesNotContain("targets monitored", body, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/how-it-works")]
    [InlineData("/features")]
    [InlineData("/pricing")]
    public async Task NoPageCallsACheckATarget(string path)
    {
        // SPEC-01 fixes one word per object and lists the words we never use for it. The landing page
        // said "target" eleven times while the glossary published on the same site promised we never
        // would. The check is on the rendered text, so the CSS class names that happen to contain the
        // word are not confused with copy.
        var rendered = WebUtility.HtmlDecode(await ReadAsync(path));
        var prose = TagsRemoved().Replace(rendered, " ");

        // The glossary is exempt for the obvious reason: listing the words we do not use requires
        // writing them down. Everywhere else, using one is the drift the list exists to prevent.
        Assert.DoesNotContain(" target", prose, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" sensor", prose, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose() => _application.Dispose();

    [Fact]
    public async Task TheLandingPageShowsTheProductRatherThanDrawingsOfIt()
    {
        // The reference illustrates this section because its own interface is too dense to show. Ours
        // is not, so the panels are the live demo rendered small - and the figure in the last one is
        // measured, which is a claim a drawing cannot make.
        var body = await ReadAsync("/");

        Assert.Contains("altrow-panel", body, StringComparison.Ordinal);
        Assert.Contains("Four things it does", body, StringComparison.Ordinal);
        Assert.Contains("not drawings of it", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/pricing")]
    [InlineData("/faq")]
    public async Task EveryPageEndsWithAFooterThatLeadsSomewhere(string path)
    {
        var body = await ReadAsync(path);

        foreach (var link in new[] { "/how-it-works", "/features", "/pricing", "/faq", "/security", "/terms", "/cookies" })
        {
            Assert.Contains(link, body, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex TagsRemoved();

    private async Task<string> ReadAsync(string path)
    {
        using var client = _application.CreateClient();

        return await client.GetStringAsync(new Uri(path, UriKind.Relative));
    }
}
