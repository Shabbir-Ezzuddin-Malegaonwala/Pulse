using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Incidents;

namespace Pulse.Web.Controllers;

[Authorize]
public sealed class IncidentsController(IIncidentBoard board) : Controller
{
    [HttpGet("/incidents")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await board.BoardAsync(cancellationToken));

    [HttpGet("/incidents/{id:guid}")]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var detail = await board.DetailAsync(id, cancellationToken);

        return detail is null ? NotFound() : View(detail);
    }

    [HttpPost("/incidents/{id:guid}/acknowledge")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Acknowledge(Guid id, string? note, CancellationToken cancellationToken)
    {
        // Whoever is signed in, from the principal rather than a form field: the point of the name on
        // the board is that the next person knows who to ask.
        var who = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "somebody";

        await board.AcknowledgeAsync(id, who, note, cancellationToken);

        return RedirectToAction(nameof(Detail), new { id });
    }
}
