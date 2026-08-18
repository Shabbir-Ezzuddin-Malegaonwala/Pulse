using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public sealed class CheckTargetParser : ICheckTargetParser
{
    public CheckTargetResult Parse(string url)
    {
        var trimmed = url.Trim();

        if (trimmed.Length == 0)
        {
            return CheckTargetResult.Rejected("Enter a web address.");
        }

        // "myshop.com:8080/a" would otherwise parse as the scheme "myshop.com", so a scheme is
        // recognised only by its "://" separator.
        var candidate = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || Uri.CheckHostName(uri.Host) is UriHostNameType.Unknown)
        {
            return CheckTargetResult.Rejected("That is not an address Pulse can read.");
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return CheckTargetResult.Rejected("Only http and https addresses can be monitored.");
        }

        return new CheckTargetResult(
            new CheckTarget(
                uri.Scheme == Uri.UriSchemeHttps ? CheckScheme.Https : CheckScheme.Http,
                uri.Host,
                uri.IsDefaultPort ? null : uri.Port,
                uri.PathAndQuery),
            null);
    }
}
