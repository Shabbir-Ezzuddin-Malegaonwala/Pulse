using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public sealed record CheckTarget(CheckScheme Scheme, string Host, int? Port, string Path);

public sealed record CheckTargetResult(CheckTarget? Target, string? Error)
{
    public static CheckTargetResult Rejected(string error) => new(null, error);
}
