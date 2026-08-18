using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pulse.Web.Demo;

namespace Pulse.Web.Controllers;

[AllowAnonymous]
[Route("demo")]
public sealed class DemoController(TimeProvider timeProvider) : Controller
{
    [HttpGet("healthy")]
    public ContentResult Healthy() => Ok(DemoData.ExpectedContent);

    [HttpGet("slow")]
    public async Task<ContentResult> Slow(CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(2500), timeProvider, cancellationToken);

        return Ok(DemoData.ExpectedContent);
    }

    [HttpGet("flaky")]
    public ContentResult Flaky() =>
        timeProvider.GetUtcNow().Minute % 2 == 0 ? BadGateway() : Ok(DemoData.ExpectedContent);

    [HttpGet("flap")]
    public ContentResult Flap() =>
        timeProvider.GetUtcNow().Second < 10 ? BadGateway() : Ok(DemoData.ExpectedContent);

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
