using System.Net;
using Pulse.Web.Probing;

namespace Pulse.Web.Tests;

public sealed class EndpointValidatorTests
{
    [Fact]
    public async Task APubliclyRoutableIPv4HostIsAllowed()
    {
        var validator = new EndpointValidator(new FakeDnsResolver(["93.184.216.34"]));

        var decision = await validator.ValidateAsync("example.test", CancellationToken.None);

        Assert.True(decision.IsAllowed);
        Assert.Equal([IPAddress.Parse("93.184.216.34")], decision.Addresses);
    }

    [Fact]
    public async Task APubliclyRoutableIPv6HostIsAllowed()
    {
        var validator = new EndpointValidator(new FakeDnsResolver(["2606:2800:220:1:248:1893:25c8:1946"]));

        var decision = await validator.ValidateAsync("example.test", CancellationToken.None);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public async Task AHostIsAllowedRegardlessOfThePortTheCallerWillUse()
    {
        var endpoint = new DnsEndPoint("example.test", 8443);
        var validator = new EndpointValidator(new FakeDnsResolver(["93.184.216.34"]));

        var decision = await validator.ValidateAsync(endpoint.Host, CancellationToken.None);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public async Task EveryPublicAddressIsReturnedForConnection()
    {
        var validator = new EndpointValidator(
            new FakeDnsResolver(["93.184.216.34", "8.8.8.8", "2606:2800:220:1:248:1893:25c8:1946"]));

        var decision = await validator.ValidateAsync("example.test", CancellationToken.None);

        Assert.True(decision.IsAllowed);
        Assert.Equal(
            [IPAddress.Parse("93.184.216.34"), IPAddress.Parse("8.8.8.8"), IPAddress.Parse("2606:2800:220:1:248:1893:25c8:1946")],
            decision.Addresses);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("::1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("224.0.0.1")]
    [InlineData("ff02::1")]
    [InlineData("255.255.255.255")]
    [InlineData("192.0.2.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("2001:db8::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    public async Task InternalAndReservedAddressesAreBlocked(string address)
    {
        var validator = new EndpointValidator(new FakeDnsResolver([address]));

        Assert.False(validator.IsAllowed(IPAddress.Parse(address)));
        Assert.False((await validator.ValidateAsync("looks-fine.test", CancellationToken.None)).IsAllowed);
    }

    [Theory]
    [InlineData("172.32.0.1")]
    [InlineData("172.15.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("100.63.255.255")]
    [InlineData("192.0.3.1")]
    [InlineData("2001:db9::1")]
    public void AddressesJustOutsideABlockedRangeAreAllowed(string address)
    {
        var validator = new EndpointValidator(new FakeDnsResolver([address]));

        Assert.True(validator.IsAllowed(IPAddress.Parse(address)));
    }

    [Fact]
    public async Task AHostThatLooksPublicButResolvesToAPrivateAddressIsBlocked()
    {
        var validator = new EndpointValidator(new FakeDnsResolver(["10.0.0.7"]));

        var decision = await validator.ValidateAsync("totally-public.test", CancellationToken.None);

        Assert.False(decision.IsAllowed);
        Assert.Empty(decision.Addresses);
    }

    [Fact]
    public async Task AHostResolvingToOnePublicAndOnePrivateAddressIsBlocked()
    {
        var validator = new EndpointValidator(new FakeDnsResolver(["93.184.216.34", "192.168.0.9"]));

        Assert.False((await validator.ValidateAsync("mixed.test", CancellationToken.None)).IsAllowed);
    }

    [Fact]
    public async Task AHostThatResolvesToNothingIsBlocked()
    {
        var validator = new EndpointValidator(new FakeDnsResolver(Array.Empty<string>()));

        Assert.False((await validator.ValidateAsync("nowhere.test", CancellationToken.None)).IsAllowed);
    }

    [Fact]
    public async Task DnsRebindingIsCaughtBecauseEveryValidationResolvesAgain()
    {
        var validator = new EndpointValidator(new FakeDnsResolver(["93.184.216.34"], ["10.0.0.7"]));

        Assert.True((await validator.ValidateAsync("rebind.test", CancellationToken.None)).IsAllowed);
        Assert.False((await validator.ValidateAsync("rebind.test", CancellationToken.None)).IsAllowed);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    public async Task LoopbackIsReachableOnlyWhenTheDevelopmentRelaxationIsAskedFor(string address)
    {
        Assert.False(new EndpointValidator(new FakeDnsResolver([address])).IsAllowed(IPAddress.Parse(address)));

        var relaxed = new EndpointValidator(new FakeDnsResolver([address]), allowLoopback: true);

        Assert.True(relaxed.IsAllowed(IPAddress.Parse(address)));
        Assert.True((await relaxed.ValidateAsync("localhost", CancellationToken.None)).IsAllowed);
    }

    [Fact]
    public async Task TheRelaxationOpensLoopbackAndNothingElse()
    {
        var relaxed = new EndpointValidator(new FakeDnsResolver(["169.254.169.254"]), allowLoopback: true);

        Assert.False(relaxed.IsAllowed(IPAddress.Parse("169.254.169.254")));
        Assert.False((await relaxed.ValidateAsync("metadata.test", CancellationToken.None)).IsAllowed);
    }

    [Fact]
    public async Task EveryRejectionCarriesTheSameUniformReason()
    {
        string[] addresses = ["127.0.0.1", "10.1.2.3", "169.254.169.254", "fc00::1", "255.255.255.255", "2001:db8::1"];

        var reasons = new List<string>();
        foreach (var address in addresses)
        {
            var validator = new EndpointValidator(new FakeDnsResolver([address]));
            reasons.Add((await validator.ValidateAsync("host.test", CancellationToken.None)).Reason);
        }

        var emptyDns = new EndpointValidator(new FakeDnsResolver(Array.Empty<string>()));
        reasons.Add((await emptyDns.ValidateAsync("host.test", CancellationToken.None)).Reason);

        Assert.Single(reasons.Distinct());
        Assert.NotEmpty(reasons[0]);
    }
}
