using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Management;

namespace Pulse.Web.Controllers;

[Authorize]
[Route("sites")]
public sealed class SitesController(ISiteService sites) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await sites.ListAsync(cancellationToken));

    [HttpGet("create")]
    public IActionResult Create() => View(new SiteFormViewModel());

    // Same URL as the GET so asp-action="Create" resolves to a route that accepts the post.
    [HttpPost("create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SiteFormViewModel form, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid && ModelState.Report(await sites.CreateAsync(form.Name, cancellationToken)))
        {
            return RedirectToAction(nameof(Index));
        }

        return View(form);
    }

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var name = await sites.NameAsync(id, cancellationToken);

        return name is null ? NotFound() : View(new SiteFormViewModel { Id = id, Name = name });
    }

    [HttpPost("{id:guid}/edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, SiteFormViewModel form, CancellationToken cancellationToken)
    {
        form.Id = id;

        if (ModelState.IsValid && ModelState.Report(await sites.RenameAsync(id, form.Name, cancellationToken)))
        {
            return RedirectToAction(nameof(Index));
        }

        return View(form);
    }

    [HttpGet("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var name = await sites.NameAsync(id, cancellationToken);

        return name is null ? NotFound() : View(new SiteFormViewModel { Id = id, Name = name });
    }

    [HttpPost("{id:guid}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(Guid id, CancellationToken cancellationToken) =>
        await sites.DeleteAsync(id, cancellationToken) ? RedirectToAction(nameof(Index)) : NotFound();
}
