using System.Net;

namespace Pulse.Web.Probing;

public sealed record EndpointDecision(bool IsAllowed, IPAddress[] Addresses, string Reason)
{
    // One reason for every rejection: a per-rule message tells a caller which internal hosts and ports exist.
    public const string BlockedReason = "Endpoint is not permitted.";

    public static readonly EndpointDecision Blocked = new(false, [], BlockedReason);
}
