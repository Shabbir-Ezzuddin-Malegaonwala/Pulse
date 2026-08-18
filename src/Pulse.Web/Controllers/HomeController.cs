using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Marketing;
using Pulse.Web.Models;

namespace Pulse.Web.Controllers;

public class HomeController(ILandingProjection landing) : Controller
{
    // The landing page shows the demo tenant's real state rather than an invented screenshot.
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await landing.BuildAsync(cancellationToken));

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
