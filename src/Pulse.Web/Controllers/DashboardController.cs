using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Dashboard;
using Pulse.Web.Demo;
using Pulse.Web.Tenancy;

namespace Pulse.Web.Controllers;

[Authorize]
public sealed class DashboardController(IDashboardProjection projection, ITenantContext tenantContext) : Controller
{
    [HttpGet("/dashboard")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await projection.ForTenantAsync(tenantContext.TenantId, cancellationToken));

    [HttpGet("/dashboard/fragment")]
    public async Task<IActionResult> Fragment(CancellationToken cancellationToken) =>
        PartialView("_Dashboard", await projection.ForTenantAsync(tenantContext.TenantId, cancellationToken));

    [AllowAnonymous]
    [HttpGet("/demo")]
    public async Task<IActionResult> Demo(CancellationToken cancellationToken) =>
        View(await projection.ForTenantAsync(DemoData.TenantId, cancellationToken));

    [AllowAnonymous]
    [HttpGet("/demo/fragment")]
    public async Task<IActionResult> DemoFragment(CancellationToken cancellationToken) =>
        PartialView("_Dashboard", await projection.ForTenantAsync(DemoData.TenantId, cancellationToken));
}
