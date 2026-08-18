namespace Pulse.Web.Domain;

public sealed class Check : ITenantScoped
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;

    public CheckKind Kind { get; set; }
    public CheckScheme? Scheme { get; set; }
    public required string Host { get; set; }
    public string? Path { get; set; }
    public int? Port { get; set; }

    public int IntervalSeconds { get; set; }
    public int TimeoutMs { get; set; }
    public int RetryDelaySeconds { get; set; }
    public int FailureThreshold { get; set; }
    public int? DegradedMs { get; set; }

    public string? ExpectContent { get; set; }
    public string? ForbidContent { get; set; }

    public bool IsEnabled { get; set; }
    public bool IsPublic { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
