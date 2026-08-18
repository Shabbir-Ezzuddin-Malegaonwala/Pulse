using Pulse.Web.Domain;

namespace Pulse.Web.Checking;

public sealed record ProbeOutcome(
    CheckStatus Status,
    int? ResponseMs,
    int? StatusCode,
    ErrorKind? ErrorKind,
    string? ErrorDetail,
    DateTimeOffset? TlsExpiresAt);
