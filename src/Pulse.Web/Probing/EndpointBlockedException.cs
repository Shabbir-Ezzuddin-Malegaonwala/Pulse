namespace Pulse.Web.Probing;

// Maps to ErrorKind.Blocked; the executor slice performs that mapping.
public sealed class EndpointBlockedException() : Exception(EndpointDecision.BlockedReason);
