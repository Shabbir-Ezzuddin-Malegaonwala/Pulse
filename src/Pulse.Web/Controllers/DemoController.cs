using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Demo;

namespace Pulse.Web.Controllers;

[AllowAnonymous]
[Route("demo")]
public sealed class DemoController(TimeProvider timeProvider) : Controller
{
    // The trailing catch-all lets one endpoint stand in for several distinct pages, so the demo account
    // reads as a site with named children rather than as the same address repeated.
    [HttpGet("healthy/{**page}")]
    public ContentResult Healthy() => Ok(DemoData.ExpectedContent);

    [HttpGet("slow/{**page}")]
    public async Task<ContentResult> Slow(CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(2500), timeProvider, cancellationToken);

        return Ok(DemoData.ExpectedContent);
    }

    [HttpGet("flaky/{**page}")]
    public ContentResult Flaky() =>
        timeProvider.GetUtcNow().Minute % 2 == 0 ? BadGateway() : Ok(DemoData.ExpectedContent);

    // A failure window shorter than the probe interval can never repeat, so this target is the one that
    // demonstrates a single failure being refused an incident.
    [HttpGet("flap/{**page}")]
    public ContentResult Flap()
    {
        var now = timeProvider.GetUtcNow();

        return now.Minute % 10 == 0 && now.Second < 20 ? BadGateway() : Ok(DemoData.ExpectedContent);
    }

    [HttpGet("missing-content")]
    public ContentResult MissingContent() => Ok("Pulse demo response without the expected marker.");

    private static ContentResult Ok(string body) => Body(StatusCodes.Status200OK, body);

    private static ContentResult BadGateway() => Body(StatusCodes.Status502BadGateway, "Pulse demo upstream failure.");

    private static ContentResult Body(int statusCode, string content) => new()
    {
        StatusCode = statusCode,
        Content = content,
        ContentType = "text/plain",
    };
}
