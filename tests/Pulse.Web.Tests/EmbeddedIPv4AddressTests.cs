using System.Net;
using Pulse.Web.Probing;

namespace Pulse.Web.Tests;

public sealed class EmbeddedIPv4AddressTests
{
    [Theory]
    [InlineData("::127.0.0.1")]
    [InlineData("::169.254.169.254")]
    [InlineData("::10.0.0.1")]
    [InlineData("::192.168.1.1")]
    [InlineData("::172.16.0.1")]
    public void TheDeprecatedIPv4CompatibleFormIsBlocked(string address)
    {
        var validator = new EndpointValidator(new EmptyResolver());

        Assert.False(validator.IsAllowed(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("::8.8.8.8")]
    [InlineData("::1.1.1.1")]
    public void APublicAddressInTheSameFormIsStillAllowed(string address)
    {
        var validator = new EndpointValidator(new EmptyResolver());

        Assert.True(validator.IsAllowed(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("64:ff9b::169.254.169.254")]
    [InlineData("64:ff9b::10.0.0.1")]
    [InlineData("64:ff9b::192.168.1.1")]
    [InlineData("64:ff9b::127.0.0.1")]
    public void TheNat64PrefixAlsoEmbedsIPv4AndMustBeBlocked(string address)
    {
        // 64:ff9b::/96 is the well-known NAT64 prefix: the last four bytes are an IPv4 address.
        // Unlike ::ffff:a.b.c.d its leading bytes are not zero, so the existing unwrap does not
        // notice it, and on a network with a NAT64 gateway it reaches the private address.
        var validator = new EndpointValidator(new EmptyResolver());

        Assert.False(validator.IsAllowed(IPAddress.Parse(address)));
    }

    private sealed class EmptyResolver : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(Array.Empty<IPAddress>());
    }
}
