namespace Pulse.Web.Domain;

public sealed class Incident : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CheckId { get; set; }
    public Check Check { get; set; } = null!;

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public ResolutionReason? ResolutionReason { get; set; }
    public ErrorKind? LastErrorKind { get; set; }
    public DateTimeOffset? NotifiedAt { get; set; }
}
