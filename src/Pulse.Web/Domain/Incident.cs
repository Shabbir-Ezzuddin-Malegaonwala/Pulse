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

    // Somebody has seen this and is dealing with it. An outage nobody has picked up and an outage
    // being worked on are different situations, and a board that cannot tell them apart makes the
    // second person duplicate the first person's work.
    public DateTimeOffset? AcknowledgedAt { get; set; }

    public string? AcknowledgedBy { get; set; }

    public string? AcknowledgedNote { get; set; }
}
