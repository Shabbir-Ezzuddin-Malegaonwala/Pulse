namespace Pulse.Web.Domain;

public sealed class CheckResult : ITenantScoped
{
    public Guid CheckId { get; set; }
    public Guid TenantId { get; set; }

    public DateTimeOffset ScheduledFor { get; set; }

    // The check's interval at the moment this observation was taken. Availability asks how long an
    // observation vouches for, and the answer belongs to the observation, not to the check's current
    // configuration: reading the live interval made every past observation shrink when the interval
    // was shortened, silently rewriting months of published history.
    public int IntervalSeconds { get; set; }

    public DateTimeOffset CheckedAt { get; set; }
    public CheckStatus Status { get; set; }

    public int? ResponseMs { get; set; }
    public int? StatusCode { get; set; }
    public ErrorKind? ErrorKind { get; set; }
    public string? ErrorDetail { get; set; }
    public DateTimeOffset? TlsExpiresAt { get; set; }

    public string ObservedFrom { get; set; } = "local";
}
