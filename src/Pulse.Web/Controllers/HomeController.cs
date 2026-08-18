using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Dashboard;
using Pulse.Web.Demo;
using Pulse.Web.Models;

namespace Pulse.Web.Controllers;

public class HomeController(IDashboardProjection projection) : Controller
{
    // The landing page shows the demo tenant's real state rather than an invented screenshot.
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await projection.ForTenantAsync(DemoData.TenantId, cancellationToken));

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
