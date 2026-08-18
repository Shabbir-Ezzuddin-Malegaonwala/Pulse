using System.Net.Sockets;
using Pulse.Web.Domain;
using Pulse.Web.Probing;

namespace Pulse.Web.Checking;

public sealed class TcpCheckProbe(IEndpointValidator validator, TimeProvider timeProvider) : ICheckProbe
{
    public bool CanProbe(CheckKind kind) => kind == CheckKind.Tcp;

    public async Task<ProbeOutcome> ProbeAsync(Check check, CancellationToken cancellationToken)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(check.TimeoutMs);

        var started = timeProvider.GetTimestamp();

        try
        {
            var decision = await validator.ValidateAsync(check.Host, attempt.Token);

            if (!decision.IsAllowed)
            {
                return new ProbeOutcome(CheckStatus.Down, null, null, ErrorKind.Blocked, decision.Reason, null);
            }

            using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            // Connect to the addresses just validated: a second lookup can answer differently.
            await socket.ConnectAsync(decision.Addresses, check.Port!.Value, attempt.Token);

            var elapsedMs = (int)timeProvider.GetElapsedTime(started).TotalMilliseconds;
            var status = check.DegradedMs is int degradedMs && elapsedMs > degradedMs ? CheckStatus.Degraded : CheckStatus.Up;

            return new ProbeOutcome(status, elapsedMs, null, null, null, null);
        }
        // Our timeout and application shutdown both cancel; only ours is an outage worth recording.
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProbeOutcome(CheckStatus.Down, null, null, ErrorKind.Timeout, "The connection exceeded the configured timeout.", null);
        }
        catch (SocketException ex)
        {
            var kind = ex.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain
                ? ErrorKind.Dns
                : ErrorKind.Tcp;

            return new ProbeOutcome(CheckStatus.Down, null, null, kind, ex.Message, null);
        }
    }
}
