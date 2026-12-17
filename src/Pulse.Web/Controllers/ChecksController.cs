using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Checking;
using Pulse.Web.Management;

namespace Pulse.Web.Controllers;

[Authorize]
public sealed class ChecksController(ICheckService checks, ISiteService sites, ICheckRunner runner) : Controller
{
    [HttpGet("/checks/{id:guid}")]
    public async Task<IActionResult> Detail(Guid id, bool? ran, CancellationToken cancellationToken)
    {
        var detail = await checks.DetailAsync(id, cancellationToken);

        // Says what the button did. Without it a press that landed on an already-answered slot
        // looks identical to one that did nothing at all, which reads as the button being broken.
        ViewData["RunOutcome"] = ran switch
        {
            true => "Checked just now.",
            false => "That interval had already been checked, so this is the answer we have.",
            null => null,
        };

        return detail is null ? NotFound() : View(detail);
    }

    // The scheduler reaches the same seam with the slot it was due for; this one asks the runner
    // for the slot the check is currently inside. Wall-clock time was used here, which gave every
    // press its own key and made the "pressing twice cannot produce two observations" contract
    // false, on a path that also moves status and can send an alert.
    [HttpPost("/checks/{id:guid}/run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Run(Guid id, CancellationToken cancellationToken)
    {
        if (await checks.ExistingAsync(id, cancellationToken) is null)
        {
            return NotFound();
        }

        var ran = await runner.RunNowAsync(id, cancellationToken);

        return RedirectToAction(nameof(Detail), new { id, ran });
    }

    [HttpGet("/sites/{siteId:guid}/checks/create")]
    public async Task<IActionResult> Create(Guid siteId, CancellationToken cancellationToken)
    {
        var name = await sites.NameAsync(siteId, cancellationToken);

        return name is null
            ? NotFound()
            : View(await NewFormAsync(new CheckFormViewModel { SiteId = siteId, SiteName = name }, cancellationToken));
    }

    // Same URL as the GET so asp-action="Create" resolves to a route that accepts the post.
    [HttpPost("/sites/{siteId:guid}/checks/create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Guid siteId, CheckFormViewModel form, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid && ModelState.Report(await checks.CreateAsync(siteId, form, cancellationToken)))
        {
            return RedirectToAction("Index", "Sites");
        }

        form.SiteId = siteId;
        form.SiteName = await sites.NameAsync(siteId, cancellationToken) ?? string.Empty;

        return View(await WithPlanAsync(form, cancellationToken));
    }

    [HttpGet("/checks/{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var form = await checks.ExistingAsync(id, cancellationToken);

        return form is null ? NotFound() : View(await WithPlanAsync(form, cancellationToken));
    }

    [HttpPost("/checks/{id:guid}/edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, CheckFormViewModel form, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid && ModelState.Report(await checks.UpdateAsync(id, form, cancellationToken)))
        {
            return RedirectToAction("Index", "Sites");
        }

        var existing = await checks.ExistingAsync(id, cancellationToken);

        if (existing is null)
        {
            return NotFound();
        }

        form.Id = id;
        form.SiteId = existing.SiteId;
        form.SiteName = existing.SiteName;
        form.Target = existing.Target;

        return View(await WithPlanAsync(form, cancellationToken));
    }

    [HttpPost("/checks/{id:guid}/pause")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Pause(Guid id, CancellationToken cancellationToken) =>
        await checks.SetEnabledAsync(id, isEnabled: false, cancellationToken) is null
            ? NotFound()
            : RedirectToAction("Index", "Sites");

    [HttpPost("/checks/{id:guid}/resume")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resume(Guid id, CancellationToken cancellationToken) =>
        await checks.SetEnabledAsync(id, isEnabled: true, cancellationToken) is null
            ? NotFound()
            : RedirectToAction("Index", "Sites");

    [HttpGet("/checks/{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var form = await checks.ExistingAsync(id, cancellationToken);

        return form is null ? NotFound() : View(form);
    }

    [HttpPost("/checks/{id:guid}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(Guid id, CancellationToken cancellationToken) =>
        await checks.DeleteAsync(id, cancellationToken) is null
            ? NotFound()
            : RedirectToAction("Index", "Sites");

    // The form is told what it will be judged by. D-12 requires the floor to be stated before
    // submission and to name the plan, so that meeting the rule does not require being refused first.
    // A blank form must not offer a value it is going to refuse. Only for a new form: on redisplay the
    // number in the box is the one the person typed, and replacing it would hide their mistake from them.
    private async Task<CheckFormViewModel> NewFormAsync(CheckFormViewModel form, CancellationToken cancellationToken)
    {
        var stamped = await WithPlanAsync(form, cancellationToken);

        if (stamped.IntervalSeconds < stamped.IntervalFloorSeconds)
        {
            stamped.IntervalSeconds = stamped.IntervalFloorSeconds;
        }

        return stamped;
    }

    private async Task<CheckFormViewModel> WithPlanAsync(CheckFormViewModel form, CancellationToken cancellationToken)
    {
        var plan = await checks.PlanAsync(cancellationToken);

        form.PlanName = plan.ToString();
        form.IntervalFloorSeconds = Plans.MinimumIntervalSeconds(plan);
        form.CheckLimit = Plans.CheckLimit(plan);
        form.ChecksUsed = await checks.CountAsync(cancellationToken);

        return form;
    }
}
