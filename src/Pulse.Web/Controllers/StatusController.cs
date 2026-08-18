using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Status;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Controllers;

[Authorize]
[Route("status")]
public sealed class StatusController(IStatusPageProjection projection, ITenantContext tenantContext) : Controller
{
    [AllowAnonymous]
    [HttpGet("{tenantId:guid}")]
    public async Task<IActionResult> Index(Guid tenantId, CancellationToken cancellationToken) =>
        await projection.ForTenantAsync(tenantId, cancellationToken) is StatusPageViewModel page
            ? View(page)
            : NotFound();

    // The signed-in owner reaches their own page without having to know their tenant id.
    [HttpGet("")]
    public IActionResult Mine() => RedirectToAction(nameof(Index), new { tenantId = tenantContext.TenantId });
}
