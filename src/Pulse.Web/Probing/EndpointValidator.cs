using System.Net;
using System.Net.Sockets;

namespace Pulse.Web.Probing;

// allowLoopback is set only in Development, where the demo monitors this application's own endpoints.
public sealed class EndpointValidator(IDnsResolver resolver, bool allowLoopback = false) : IEndpointValidator
{
    public bool IsAllowed(IPAddress address)
    {
        // ::1 unwraps to 0.0.0.1 below and is then blocked as 0.0.0.0/8, so loopback is settled first.
        if (IPAddress.IsLoopback(address))
        {
            return allowLoopback;
        }

        // Both ::ffff:127.0.0.1 and the deprecated ::127.0.0.1 embed an IPv4 address where no IPv6
        // rule can see it, so anything carrying one is evaluated in its IPv4 form.
        var candidate = address;

        if (address.IsIPv4MappedToIPv6)
        {
            candidate = address.MapToIPv4();
        }
        else if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();

            // ::a.b.c.d, or the NAT64 prefix 64:ff9b::/96, which also carries an IPv4 address in its
            // last four bytes. Nothing is an ordinary host inside 64:ff9b::/32, so reading one that
            // way cannot mistake a legitimate address for an embedded one.
            if (bytes.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0 || IsNat64(bytes))
            {
                candidate = new IPAddress(bytes.AsSpan(12));
            }
        }

        if (IPAddress.IsLoopback(candidate))
        {
            return allowLoopback;
        }

        if (candidate.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var v6 = candidate.GetAddressBytes();

            return !candidate.Equals(IPAddress.IPv6Any)
                && !candidate.IsIPv6LinkLocal
                && !candidate.IsIPv6UniqueLocal
                && !candidate.IsIPv6Multicast
                // 2001:db8::/32, the documentation range.
                && !(v6[0] == 0x20 && v6[1] == 0x01 && v6[2] == 0x0d && v6[3] == 0xb8);
        }

        var v4 = candidate.GetAddressBytes();

        return (v4[0], v4[1]) switch
        {
            (0, _) => false,
            (10, _) => false,
            (100, >= 64 and <= 127) => false,
            (169, 254) => false,
            (172, >= 16 and <= 31) => false,
            // Two separate /24s inside 192.0/16, and only these two. 192.0.0.0/24 is RFC 6890 IETF
            // Protocol Assignments and carries live infrastructure - 192.0.0.1 is the DS-Lite border
            // relay on many networks - so it was the dangerous one, and it was the one being allowed.
            // 192.0.2.0/24 is documentation. The rest of 192.0/16 is ordinary public space.
            (192, 0) => v4[2] is not (0 or 2),
            (192, 168) => false,
            (198, 51) => v4[2] != 100,
            (198, 18 or 19) => false, // RFC 2544 benchmarking
            (203, 0) => v4[2] != 113,
            ( >= 224, _) => false, // multicast, reserved and the broadcast address
            _ => true,
        };
    }

    // 64:ff9b::/96 (RFC 6052) and 64:ff9b:1::/48 (RFC 8215) both begin 0064:ff9b.
    private static bool IsNat64(ReadOnlySpan<byte> bytes) =>
        bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b;

    public async Task<EndpointDecision> ValidateAsync(string host, CancellationToken cancellationToken)
    {
        var addresses = await resolver.ResolveAsync(host, cancellationToken);

        // A host that resolves to any internal address is not a host we probe, whatever else it resolves to.
        return addresses.Length > 0 && Array.TrueForAll(addresses, IsAllowed)
            ? new EndpointDecision(true, addresses, string.Empty)
            : EndpointDecision.Blocked;
    }
}
