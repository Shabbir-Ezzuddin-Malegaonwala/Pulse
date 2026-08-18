using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public interface ICheckProbe
{
    bool CanProbe(CheckKind kind);

    Task<ProbeOutcome> ProbeAsync(Check check, CancellationToken cancellationToken);
}
