using System.ComponentModel.DataAnnotations;
using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public sealed class CheckFormViewModel
{
    public Guid Id { get; set; }

    public Guid SiteId { get; set; }

    public string SiteName { get; set; } = string.Empty;

    public string Target { get; set; } = string.Empty;

    [Display(Name = "What to monitor")]
    public CheckKind Kind { get; set; }

    [Display(Name = "Web address")]
    [StringLength(2048)]
    public string? Url { get; set; }

    [Display(Name = "Host")]
    [StringLength(255)]
    public string? Host { get; set; }

    [Display(Name = "Port")]
    [Range(1, 65535)]
    public int? Port { get; set; }

    [Display(Name = "Interval (seconds)")]
    [Range(CheckRules.MinIntervalSeconds, CheckRules.MaxIntervalSeconds)]
    public int IntervalSeconds { get; set; } = 60;

    [Display(Name = "Timeout (ms)")]
    [Range(1, 3_600_000)]
    public int TimeoutMs { get; set; } = 5000;

    [Display(Name = "Retry delay (seconds)")]
    [Range(1, CheckRules.MaxIntervalSeconds)]
    public int RetryDelaySeconds { get; set; } = 30;

    [Display(Name = "Failure threshold")]
    [Range(1, 100)]
    public int FailureThreshold { get; set; } = 2;

    [Display(Name = "Degraded above (ms)")]
    [Range(1, 3_600_000)]
    public int? DegradedMs { get; set; }

    [Display(Name = "Expect content")]
    public string? ExpectContent { get; set; }

    [Display(Name = "Forbid content")]
    public string? ForbidContent { get; set; }

    [Display(Name = "Show on the public status page")]
    public bool IsPublic { get; set; }
}
