using Pulse.Web.Checking;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

internal sealed class FakeCheckProbe(params ProbeOutcome[] outcomes) : ICheckProbe
{
    private int _calls;

    public bool CanProbe(CheckKind kind) => true;

    public Task<ProbeOutcome> ProbeAsync(Check check, CancellationToken cancellationToken)
    {
        var outcome = outcomes[Math.Min(_calls, outcomes.Length - 1)];
        _calls++;

        return Task.FromResult(outcome);
    }
}
