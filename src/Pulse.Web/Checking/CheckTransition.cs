using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed record CheckTransition(
    CheckStatus From,
    CheckStatus To,
    int ConsecutiveFailures,
    bool CrossedFailureThreshold,
    bool Recovered);
