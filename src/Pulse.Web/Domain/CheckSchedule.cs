namespace Pulse.Web.Domain;

public sealed class CheckSchedule : ITenantScoped
{
    public Guid CheckId { get; set; }
    public Check Check { get; set; } = null!;
    public Guid TenantId { get; set; }

    public DateTimeOffset NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public CheckStatus LatestStatus { get; set; }
    public int ConsecutiveFailures { get; set; }
}
