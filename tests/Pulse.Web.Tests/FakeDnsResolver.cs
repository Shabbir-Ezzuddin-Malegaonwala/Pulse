using System.Net;
using Pulse.Web.Probing;

namespace Pulse.Web.Tests;

internal sealed class FakeDnsResolver(params string[][] responses) : IDnsResolver
{
    private int _calls;

    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        var response = responses[Math.Min(_calls, responses.Length - 1)];
        _calls++;

        return Task.FromResult(Array.ConvertAll(response, IPAddress.Parse));
    }
}
