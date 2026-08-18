using System.Net;

namespace Pulse.Web.Probing;

public interface IEndpointValidator
{
    bool IsAllowed(IPAddress address);

    Task<EndpointDecision> ValidateAsync(string host, CancellationToken cancellationToken);
}
