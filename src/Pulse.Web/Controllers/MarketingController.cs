using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Pulse.Web.Marketing;

namespace Pulse.Web.Controllers;

// The pages a stranger reads before deciding whether to trust us with the question "is my site up".
// Anonymous explicitly: the authorisation fallback denies anything that does not say otherwise, and
// a marketing page behind a sign-in is worse than no marketing page.
[AllowAnonymous]
public sealed class MarketingController(IOptions<ContactOptions> contact) : Controller
{
    [HttpGet("/how-it-works")]
    public IActionResult HowItWorks() => View();

    [HttpGet("/features")]
    public IActionResult Features() => View();

    [HttpGet("/pricing")]
    public IActionResult Pricing() => View(PlanDetail.All);

    [HttpGet("/security")]
    public IActionResult Security() => View();

    [HttpGet("/faq")]
    public IActionResult Faq() => View();

    [HttpGet("/help/glossary")]
    public IActionResult Glossary() => View();

    [HttpGet("/about")]
    public IActionResult About() => View();

    [HttpGet("/contact")]
    public IActionResult Contact() => View(contact.Value);

    [HttpGet("/terms")]
    public IActionResult Terms() => View();

    [HttpGet("/cookies")]
    public IActionResult Cookies() => View();
}
