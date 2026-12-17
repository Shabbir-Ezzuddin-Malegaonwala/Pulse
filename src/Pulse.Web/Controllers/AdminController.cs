using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Administration;
using Pulse.Web.Domain;

namespace Pulse.Web.Controllers;

// Every action here reads across accounts. The policy is the only thing standing between this
// controller and the whole platform, so it is declared on the class rather than per action - a new
// action added below inherits it instead of being born open.
[Authorize(Policy = PlatformAdmin.Policy)]
public sealed class AdminController(IPlatformService platform) : Controller
{
    private const int _activityRows = 200;

    [HttpGet("/admin")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await platform.OverviewAsync(cancellationToken));

    [HttpGet("/admin/accounts")]
    public async Task<IActionResult> Accounts(string? q, CancellationToken cancellationToken)
    {
        ViewData["Search"] = q;

        return View(await platform.AccountsAsync(q, cancellationToken));
    }

    [HttpGet("/admin/accounts/{tenantId:guid}")]
    public async Task<IActionResult> Account(Guid tenantId, CancellationToken cancellationToken)
    {
        var detail = await platform.AccountAsync(tenantId, Administrator, cancellationToken);

        return detail is null ? NotFound() : View(detail);
    }

    [HttpPost("/admin/accounts/{tenantId:guid}/plan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Plan(Guid tenantId, PlanTier plan, string? reason, CancellationToken cancellationToken)
    {
        var changed = await platform.ChangePlanAsync(tenantId, plan, reason ?? string.Empty, Administrator, cancellationToken);

        return changed ? RedirectToAction(nameof(Account), new { tenantId }) : NotFound();
    }

    [HttpPost("/admin/accounts/{tenantId:guid}/active")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Active(Guid tenantId, bool isActive, string? reason, CancellationToken cancellationToken)
    {
        var changed = await platform.SetActiveAsync(tenantId, isActive, reason ?? string.Empty, Administrator, cancellationToken);

        return changed ? RedirectToAction(nameof(Account), new { tenantId }) : NotFound();
    }

    [HttpGet("/admin/activity")]
    public async Task<IActionResult> Activity(CancellationToken cancellationToken) =>
        View(await platform.ActivityAsync(_activityRows, cancellationToken));

    // The signed-in administrator's own address, recorded against everything they do. Taken from the
    // principal rather than from a form, so it cannot be typed in as somebody else.
    private string Administrator =>
        User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "unknown";
}
