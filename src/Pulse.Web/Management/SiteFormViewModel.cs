using System.ComponentModel.DataAnnotations;
using Pulse.Web.Domain;

namespace Pulse.Web.Management;

public sealed class SiteFormViewModel
{
    public Guid Id { get; set; }

    [Required(ErrorMessage = "Give this group of checks a name.")]
    [StringLength(255, MinimumLength = 1)]
    public string Name { get; set; } = string.Empty;
}

public sealed record SiteRowViewModel(
    Guid Id,
    string Name,
    int CheckCount,
    CheckStatus Status,
    IReadOnlyList<CheckRowViewModel> Checks);

public sealed record CheckRowViewModel(Guid Id, string Target, CheckStatus Status, bool IsEnabled);
