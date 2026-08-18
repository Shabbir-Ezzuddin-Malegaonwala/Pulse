namespace Pulse.Web.Domain;

public sealed class CheckResult : ITenantScoped
{
    public Guid CheckId { get; set; }
    public Guid TenantId { get; set; }

    public DateTimeOffset ScheduledFor { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public CheckStatus Status { get; set; }

    public int? ResponseMs { get; set; }
    public int? StatusCode { get; set; }
    public ErrorKind? ErrorKind { get; set; }
    public string? ErrorDetail { get; set; }
    public DateTimeOffset? TlsExpiresAt { get; set; }

    public string ObservedFrom { get; set; } = "local";
}
