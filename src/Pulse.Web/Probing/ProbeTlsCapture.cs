using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Pulse.Web.Probing;

public sealed class ProbeTlsCapture
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _expiries = new(StringComparer.OrdinalIgnoreCase);

    // Connections are pooled, so the handshake does not run on every probe and the expiry has to be remembered.
    public bool Validate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (sender is SslStream { TargetHostName.Length: > 0 } stream && certificate is X509Certificate2 presented)
        {
            _expiries[stream.TargetHostName] = new DateTimeOffset(presented.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        }

        return errors == SslPolicyErrors.None;
    }

    public DateTimeOffset? ExpiryFor(string host) => _expiries.TryGetValue(host, out var expiry) ? expiry : null;
}
