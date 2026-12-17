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

    // Stated on the form as well as enforced on save, because a rule a person only meets by being
    // refused is a rule they were never told.
    public int IntervalFloorSeconds { get; set; } = CheckRules.MinIntervalSeconds;

    public string PlanName { get; set; } = string.Empty;

    // How many checks the account has, and may have. Stated on the form for the same reason the
    // interval floor is: a limit somebody only meets by being refused is a limit they were never told.
    public int ChecksUsed { get; set; }

    public int CheckLimit { get; set; }

    [Display(Name = "Interval (seconds)")]
    [Range(CheckRules.MinIntervalSeconds, CheckRules.MaxIntervalSeconds)]
    public int IntervalSeconds { get; set; } = 60;

    [Display(Name = "Timeout (ms)")]
    [Range(CheckRules.MinTimeoutMs, CheckRules.MaxTimeoutMs)]
    public int TimeoutMs { get; set; } = 5000;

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
