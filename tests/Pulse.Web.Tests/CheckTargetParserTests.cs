using Pulse.Web.Domain;
using Pulse.Web.Management;

namespace Pulse.Web.Tests;

public sealed class CheckTargetParserTests
{
    private readonly CheckTargetParser _parser = new();

    [Theory]
    [InlineData("https://myshop.com/checkout", CheckScheme.Https, "myshop.com", null, "/checkout")]
    [InlineData("myshop.com/checkout", CheckScheme.Https, "myshop.com", null, "/checkout")]
    [InlineData("http://example.com:8080/a", CheckScheme.Http, "example.com", 8080, "/a")]
    [InlineData("https://example.com", CheckScheme.Https, "example.com", null, "/")]
    public void AnAddressAPersonWouldTypeBecomesItsParts(
        string input,
        CheckScheme scheme,
        string host,
        int? port,
        string path)
    {
        var target = _parser.Parse(input).Target;

        Assert.NotNull(target);
        Assert.Equal(scheme, target.Scheme);
        Assert.Equal(host, target.Host);
        Assert.Equal(port, target.Port);
        Assert.Equal(path, target.Path);
    }

    [Theory]
    [InlineData("ftp://example.com")]
    [InlineData("not a url")]
    [InlineData("")]
    public void AnAddressPulseCannotProbeIsRejectedWithAReason(string input)
    {
        var result = _parser.Parse(input);

        Assert.Null(result.Target);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void AHostAndPortWithNoSchemeIsNotMistakenForAScheme()
    {
        var target = _parser.Parse("localhost:5080/demo/healthy").Target;

        Assert.NotNull(target);
        Assert.Equal(CheckScheme.Https, target.Scheme);
        Assert.Equal("localhost", target.Host);
        Assert.Equal(5080, target.Port);
    }
}
