using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;

namespace Pulse.Web.Probing;

public sealed class ProbeHttpClient(IEndpointValidator validator)
{
    public const string Name = "probe";

    [SuppressMessage("Reliability", "CA2000", Justification = "The returned NetworkStream owns the socket; a failed connect disposes it.")]
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var decision = await validator.ValidateAsync(context.DnsEndPoint.Host, cancellationToken);

        if (!decision.IsAllowed)
        {
            throw new EndpointBlockedException();
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            // Connect to the addresses just validated: a second lookup can answer differently.
            await socket.ConnectAsync(decision.Addresses, context.DnsEndPoint.Port, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new NetworkStream(socket, ownsSocket: true);
    }
}
