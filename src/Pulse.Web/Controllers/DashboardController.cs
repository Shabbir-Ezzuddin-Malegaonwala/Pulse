using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Dashboard;
using Pulse.Web.Demo;

namespace Pulse.Web.Controllers;

[AllowAnonymous]
public sealed class DashboardController(IDashboardProjection projection) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await projection.ForTenantAsync(DemoData.TenantId, cancellationToken));

    public async Task<IActionResult> Fragment(CancellationToken cancellationToken) =>
        PartialView("_Dashboard", await projection.ForTenantAsync(DemoData.TenantId, cancellationToken));
}
