using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Checking;
using Pulse.Web.Management;

namespace Pulse.Web.Controllers;

[Authorize]
public sealed class ChecksController(ICheckService checks, ISiteService sites, ICheckRunner runner) : Controller
{
    [HttpGet("/checks/{id:guid}")]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var detail = await checks.DetailAsync(id, cancellationToken);

        return detail is null ? NotFound() : View(detail);
    }

    // The scheduler reaches the same seam with the slot it was due for; this one is due now.
    [HttpPost("/checks/{id:guid}/run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Run(Guid id, CancellationToken cancellationToken)
    {
        if (await checks.ExistingAsync(id, cancellationToken) is null)
        {
            return NotFound();
        }

        await runner.RunAsync(id, DateTimeOffset.UtcNow, cancellationToken);

        return RedirectToAction(nameof(Detail), new { id });
    }

    [HttpGet("/sites/{siteId:guid}/checks/create")]
    public async Task<IActionResult> Create(Guid siteId, CancellationToken cancellationToken)
    {
        var name = await sites.NameAsync(siteId, cancellationToken);

        return name is null ? NotFound() : View(new CheckFormViewModel { SiteId = siteId, SiteName = name });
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

        return View(form);
    }

    [HttpGet("/checks/{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var form = await checks.ExistingAsync(id, cancellationToken);

        return form is null ? NotFound() : View(form);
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

        return View(form);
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
}
