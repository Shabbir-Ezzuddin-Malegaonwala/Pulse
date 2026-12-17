using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Pulse.Web.Domain;

namespace Pulse.Web.Tests;

[Collection(nameof(PostgresCollectionDefinition))]
public sealed class CheckDetailTests(PostgresFixture fixture) : IDisposable
{
    private readonly PulseApplication _application = new(fixture.ConnectionString);
    private int _accounts;

    [Fact]
    public async Task RunNowProducesAnObservationWithoutTheSchedulerBeingInvolved()
    {
        using var browser = Browser();
        var (tenantId, checkId) = await MonitoredAsync(browser, "run-now.example");
        var path = FormattableString.Invariant($"/checks/{checkId}");

        using (var before = fixture.ContextFor(tenantId))
        {
            Assert.Empty(await before.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());
        }

        var response = await browser.SubmitAsync(path, [], actionContains: "/run");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var after = fixture.ContextFor(tenantId);

        Assert.Single(await after.CheckResults.Where(r => r.CheckId == checkId).ToListAsync());
    }

    [Fact]
    public async Task TheDetailPageAnswersWhatItIsDoingUptimeOutagesAndHistory()
    {
        using var browser = Browser();
        var (tenantId, checkId) = await MonitoredAsync(browser, "history.example");
        var now = DateTimeOffset.UtcNow;

        using (var seed = fixture.ContextFor(tenantId))
        {
            (await seed.Checks.SingleAsync()).CreatedAt = now.AddMinutes(-91);

            // Eighty-one of the observations below succeed, so the schedule must say the address has
            // answered. A fixture with successful results and a null LastSuccessAt describes a state
            // that cannot occur, and the product now reads that field to decide whether it has any
            // availability to report at all.
            var schedule = await seed.CheckSchedules.SingleAsync();

            schedule.LastSuccessAt = now.AddMinutes(-1);
            schedule.LastRunAt = now.AddMinutes(-1);
            schedule.LatestStatus = CheckStatus.Up;

            // Ninety observations at the check's one-minute interval, nine of them failures.
            for (var minute = 90; minute >= 1; minute--)
            {
                var down = minute is >= 40 and < 49;
                seed.CheckResults.Add(new CheckResult
                {
                    CheckId = checkId,
                    ScheduledFor = now.AddMinutes(-minute),
                    CheckedAt = now.AddMinutes(-minute),
                    IntervalSeconds = 60,
                    Status = down ? CheckStatus.Down : CheckStatus.Up,
                    ResponseMs = down ? null : 42,
                    StatusCode = down ? 502 : 200,
                    ErrorKind = down ? ErrorKind.Http : null,
                });
            }

            seed.Incidents.Add(new Incident
            {
                Id = Guid.NewGuid(),
                CheckId = checkId,
                StartedAt = now.AddMinutes(-48),
                ConfirmedAt = now.AddMinutes(-47),
                ResolvedAt = now.AddMinutes(-39),
                ResolutionReason = ResolutionReason.Recovered,
                LastErrorKind = ErrorKind.Http,
            });
            await seed.SaveChangesAsync();
        }

        var page = await browser.GetAsync(FormattableString.Invariant($"/checks/{checkId}"));

        // D-18: two decimals, always. Three of the four places that print a percentage used "0.##".
        Assert.Contains("90.00%", page, StringComparison.Ordinal);
        Assert.Contains("24 hours", page, StringComparison.Ordinal);
        Assert.Contains("of data", page, StringComparison.Ordinal);
        Assert.Contains(now.AddMinutes(-48).UtcDateTime.ToString("u", CultureInfo.InvariantCulture), page, StringComparison.Ordinal);
        Assert.Contains("Recent observations", page, StringComparison.Ordinal);
        Assert.Contains("Run now", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACheckBelongingToAnotherTenantIsNotFound()
    {
        using var mine = Browser();
        using var theirs = Browser();
        await MonitoredAsync(mine, "mine.example");
        var (_, theirCheckId) = await MonitoredAsync(theirs, "theirs.example");

        var response = await mine.GetResponseAsync(FormattableString.Invariant($"/checks/{theirCheckId}"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    public void Dispose() => _application.Dispose();

    private PulseBrowser Browser() => new(_application.CreateClient());

    private async Task<(Guid TenantId, Guid CheckId)> MonitoredAsync(PulseBrowser browser, string siteName)
    {
        var email = FormattableString.Invariant(
            $"person{Interlocked.Increment(ref _accounts)}-{Guid.NewGuid():N}@example.com");

        await browser.RegisterAsync(siteName, email);
        await browser.AddSiteAsync(siteName);

        using var context = fixture.ContextFor(Guid.Empty);
        var tenantId = await context.Users.Where(u => u.Email == email).Select(u => u.TenantId).SingleAsync();

        using var scoped = fixture.ContextFor(tenantId);
        var siteId = await scoped.Sites.Select(s => s.Id).SingleAsync();

        // Port 1 refuses immediately, so the probe answers without depending on anything listening.
        await browser.AddHttpCheckAsync(siteId, "http://localhost:1/", 300);

        return (tenantId, await scoped.Checks.Select(c => c.Id).SingleAsync());
    }
}
