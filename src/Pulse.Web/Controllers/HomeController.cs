using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Marketing;
using Pulse.Web.Models;

namespace Pulse.Web.Controllers;

// Stated explicitly rather than relied on: once the authorisation fallback becomes fail-closed,
// a controller carrying no attribute would start demanding a sign-in, and the landing page is the
// one surface that must never do that.
[AllowAnonymous]
public class HomeController(ILandingProjection landing) : Controller
{
    // The landing page shows the demo tenant's real state rather than an invented screenshot.
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await landing.BuildAsync(cancellationToken));

    public IActionResult Privacy()
    {
        return View();
    }

    // Reached by re-execution, so the response keeps the original status code while rendering a
    // page. A bare 404 renders nothing at all, which reads as the site being broken rather than the
    // address being wrong.
    [Route("/error/{code:int}")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Status(int code)
    {
        Response.StatusCode = code;

        return View("Status", code);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
