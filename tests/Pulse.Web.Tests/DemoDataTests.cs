using Pulse.Web.Demo;

namespace Pulse.Web.Tests;

// The demo account is the first thing a stranger sees, and its targets are probed continuously on a
// public schedule. Both facts make what it points at a design decision rather than an incidental one.
public sealed class DemoDataTests
{
    // RFC 2606 and RFC 6761 reserve these for documentation and testing, and IANA operates them.
    // Anything outside this set is either somebody else's traffic or another project's system.
    private static readonly string[] _reserved = ["example.com", "example.org", "example.net"];

    [Fact]
    public void EveryRemoteTargetIsAnAddressReservedForThisPurpose()
    {
        var remote = DemoData.Checks.Where(c => c.Host is not null).ToList();

        Assert.NotEmpty(remote);
        Assert.All(remote, c => Assert.Contains(c.Host, _reserved));
    }

    [Fact]
    public void NoTargetBelongsToAnotherProject()
    {
        // A hostname from unrelated work reached the demo once and was published on the status page
        // for a fortnight. The name of the offender is less important than the rule it broke.
        var hosts = string.Join(" ", DemoData.Checks.Select(c => c.Host ?? string.Empty));

        Assert.DoesNotContain("entellicore", hosts, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rubicon", hosts, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OnlyTheConfirmationFixtureIsLocal()
    {
        // Local targets demonstrate a behaviour no real host reproduces on demand, but they must
        // never reach a page a stranger reads as a customer's. Exactly one is justified.
        Assert.Single(DemoData.Checks, c => c.Host is null);
    }

    [Fact]
    public void TheDemoShowsBothAHealthySiteAndAFailingOne()
    {
        // A demo where everything fails teaches nothing, and neither does one where nothing does.
        var bySite = DemoData.Checks
            .Where(c => c.Host is not null)
            .GroupBy(c => c.SiteId)
            .ToList();

        Assert.True(bySite.Count >= 2, "The demo needs more than one site to show a contrast.");

        // "/checkout" is the deliberate broken route: a path that has never existed on a real host.
        Assert.Contains(bySite, g => g.Any(c => c.Path == "/checkout"));
        Assert.Contains(bySite, g => g.All(c => c.Path != "/checkout"));
    }
}
